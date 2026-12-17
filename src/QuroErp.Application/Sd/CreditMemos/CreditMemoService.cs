using System.Data;
using System.Globalization;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Sd.CreditMemos;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Domain.Sd.SalesReturns;
using QuroErp.Domain.Sd.Shipments;
using QuroErp.Application.Common.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Sd.CreditMemos;

/// <summary>
/// Credit Memos for price adjustments (SD-UC-004): list, find, save and delete. One save is one transaction: number (SD-BR-206),
/// header and lines. The amounts are computed on the positive values and stored negative (SD-BR-201, SD-BR-209); no stock moves
/// (SD-BR-205). Every write locks the header row and checks updatedAt (409).
/// </summary>
public sealed class CreditMemoService(
    ICreditMemoRepository memos,
    ICustomerRepository customers,
    ISalesOrderRepository orders,
    IShipmentRepository shipments,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    IBusinessPlaceRepository businessPlaces,
    ExchangeRateService exchangeRates,
    DocumentNumberService numbers,
    ICodeValidator codes,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting,
    ISalesInvoicePostingRepository postingDocuments)
{
    /// <summary>The Credit Memo does not exist, or the id is an invoice's (SD-BR-120). Arg: id.</summary>
    public const string NotFoundCode = CreditMemoRules.NotFoundCode;

    public async Task<IReadOnlyList<CreditMemoSummaryDto>> SearchAsync(CreditMemoSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await memos.SearchAsync(query, CreditMemoRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new CreditMemoSummaryDto(
            r.Id, r.DnNo, CreditMemoRules.Status(r.Status, r.TotDnAmt, r.BalAmt), r.DnDt, r.CustomerId, r.CustomerName, r.CurrencyCode,
            CreditMemoRules.Flip(r.TotDnAmt), CreditMemoRules.Flip(r.BalAmt)))];
    }

    /// <exception cref="NotFoundException">Common-E-006, also for an invoice id (SD-BR-120).</exception>
    public async Task<CreditMemoDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves a new Credit Memo with the next CM number (SD-BR-206).</summary>
    /// <exception cref="DomainException">
    /// SD-E-004, 201, 202, 207; SD-E-215 without lines or with a total not above 0; Common-E-002 for a rep code not in use (the
    /// request's or the customer's); Common-E-005 without rep, tax code or the line list; Common-E-006 for an unknown customer; SD-E-031, BC-E-412, BC-E-423 for the currency and rate; MM-E-703
    /// without a default warehouse.
    /// </exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    public async Task<CreditMemoDto> CreateAsync(SaveCreditMemoRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // BC-BR-545: the tax amount is calculated, never sent
        DocumentValidation.EnsureNotEntered(FieldRules.CreditMemoRules.Set, request, request.Lines);
        await codes.EnsureValidAsync(CodeMajors.SalesRep, Clean(request.Rep), cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var (header, lines, _) = await PrepareAsync(request, stored: null, storedLines: [], user, transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var dnNo = await numbers.NextAsync(DocumentNumberFormat.CreditMemo, header.DnDt, user, transaction, cancellationToken);
        var id = await memos.InsertAsync(dnNo, businessPlaceId, header, lines, user, companyContext.CompanyId, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        await posting.PublishAllAsync(
            [await DocumentEventAsync(PostingEventTypes.SalesInvoicePosted, id, transaction, cancellationToken)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Changes the header and the saved lines' qty, price and tax code, adds lines and deletes the lines left out, then computes the
    /// totals again (SD-BR-209, SD-BR-211). Only before the Credit Memo is applied, and not for one a document made or a void one
    /// (SD-BR-203), nor for a migrated one that took stock back (SD-BR-214). The date stays in its month (SD-BR-213).
    /// </summary>
    /// <exception cref="DomainException">SD-E-203, SD-E-212, SD-E-213, SD-E-214, SD-E-558 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">
    /// updatedAt is missing or differs, or a line id is not one of this Credit Memo or comes twice.
    /// </exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<CreditMemoDto> UpdateAsync(long id, SaveCreditMemoRequest request, string user, CancellationToken cancellationToken)
    {
        await codes.EnsureValidAsync(CodeMajors.SalesRep, Clean(request.Rep), cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, transaction, cancellationToken);
        // BC-BR-545: the tax amount is calculated, never sent
        DocumentValidation.EnsureNotEntered(FieldRules.CreditMemoRules.Set, request, request.Lines);
        SalesReturnRules.EnsureMemoEditable(row.DnNo, row.SalesReturnId);
        CreditMemoRules.EnsureNotRestocked(row.DnNo, row.Restocked);
        // BC-BR-553: a Credit Memo a document made has the original invoice's flag
        if (row.MadeByDocument && TaxIncludedRules.DiffersFromOriginal(row.TaxIncluded, request.TaxIncluded))
        {
            throw new BadRequestException(TaxIncludedRules.OriginalCode, row.OriginalDnNo ?? row.DnNo);
        }
        CreditMemoRules.EnsureEditable(row.DnNo, row.Status, row.TotDnAmt, row.BalAmt, row.MadeByDocument);
        CreditMemoRules.EnsureSameCustomer(row.CustomerId, request.CustomerId);
        CreditMemoRules.EnsureSameMonth(row.DnNo, row.DnDt, request.DnDt);
        var storedLines = await memos.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var before = await DocumentEventAsync(PostingEventTypes.SalesInvoiceVoided, id, transaction, cancellationToken);
        var (header, lines, deleted) = await PrepareAsync(request, row, storedLines, user, transaction, cancellationToken);
        if (!await memos.UpdateAsync(id, header, deleted, lines, row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md: the Credit Memo as it was is voided, then the Credit Memo as saved is posted
        await posting.PublishAllAsync(
            [before, await DocumentEventAsync(PostingEventTypes.SalesInvoicePosted, id, transaction, cancellationToken)],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Deletes the Credit Memo and its lines; nothing else changes, as it moved no stock (SD-BR-205).</summary>
    /// <exception cref="DomainException">
    /// SD-E-203 once applied, when a document made it or when it is void; SD-E-214 for a migrated one that took stock back; SD-E-558
    /// when a sales return made it.
    /// </exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, updatedAt, transaction, cancellationToken);
        SalesReturnRules.EnsureMemoEditable(row.DnNo, row.SalesReturnId);
        CreditMemoRules.EnsureNotRestocked(row.DnNo, row.Restocked);
        CreditMemoRules.EnsureEditable(row.DnNo, row.Status, row.TotDnAmt, row.BalAmt, row.MadeByDocument);
        // It moved no stock, so it is voided on its own date
        var voided = await DocumentEventAsync(PostingEventTypes.SalesInvoiceVoided, id, transaction, cancellationToken);
        if (!await memos.DeleteAsync(id, row.UpdatedAt, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await posting.PublishAllAsync([voided], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    // posting-events.md: the Credit Memo as stored, with its negative amounts
    private Task<PostingEvent?> DocumentEventAsync(
        string eventType, long id, IDbTransaction transaction, CancellationToken cancellationToken) =>
        postingDocuments.ReadAsync(eventType, id, null, companyContext.CompanyId, transaction, cancellationToken);

    private async Task<CreditMemoRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await memos.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    // Reads the customer, currency, items and tax rates, lets the Domain check each line and computes the amounts on the positive
    // values (SD-BR-209, SD-BR-231): the customer's currency (a saved Credit Memo keeps its own) at the Credit Memo date's tax rates
    private async Task<(CreditMemoSave Header, IReadOnlyList<CreditMemoLineSave> Lines, IReadOnlyList<long> Deleted)> PrepareAsync(
        SaveCreditMemoRequest request, CreditMemoRow? stored, IReadOnlyList<CreditMemoLineRow> storedLines, string user,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // The line list is the whole Credit Memo; a request without one is malformed (an empty list is a Credit Memo without lines)
        if (request.Lines is null)
        {
            throw new DomainException(CreditMemoRules.RequiredCode, "lines");
        }
        var customer = await customers.FindAsync(request.CustomerId, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(NotFoundCode, request.CustomerId);
        var c = customer.Fields;
        var (settings, rounder) = await AmountSettingsAsync(transaction, cancellationToken);
        var (currencyCode, exchangeRate) = stored is not null
            ? (stored.CurrencyCode, stored.ExchangeRate)
            : await CurrencyAsync(request, Clean(c.CurrencyCode)?.ToUpperInvariant() ?? settings.BaseCurrencyCode, settings.BaseCurrencyCode, transaction, cancellationToken);
        CheckRate(currencyCode, exchangeRate, settings, rounder);
        var warehouseId = stored?.WarehouseId
            ?? await shipments.FindDefaultWarehouseAsync(user, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(ShipmentRules.WarehouseCode, 0);

        // SD-BR-211: a saved line comes back with its id and keeps its seq and item (its qty, price and tax code may change); a line id
        // of another Credit Memo, or the same saved line twice, means the screen is stale
        var storedById = storedLines.ToDictionary(l => l.Id);
        var nextSeq = storedLines.Count == 0 ? 1 : storedLines.Max(l => l.Seq) + 1;
        var inputs = new List<(CreditMemoLineInput Input, int Seq)>();
        var seenIds = new HashSet<long>();
        foreach (var line in request.Lines)
        {
            var saved = line.Id is { } lineId
                ? (seenIds.Add(lineId) ? storedById.GetValueOrDefault(lineId) : null) ?? throw new ConcurrencyException()
                : null;
            inputs.Add((
                new CreditMemoLineInput(line.Id, saved?.ItemId ?? line.ItemId, Clean(line.ItemName), line.DnQty, line.DnPrc, line.TaxCodeId),
                saved?.Seq ?? nextSeq++));
        }
        var keptIds = inputs.Select(i => i.Input.Id).OfType<long>().ToHashSet();
        var deleted = storedLines.Where(l => !keptIds.Contains(l.Id)).Select(l => l.Id).ToList();

        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var isKr = company?.CountryCode == CountryProfiles.Kr;
        var items = (await orders.FindItemsByIdAsync(
                [.. inputs.Select(i => i.Input.ItemId).Distinct()], null, companyContext.CompanyId, transaction, cancellationToken))
            .ToDictionary(i => i.Id);
        var exemptCodeId = await orders.FindTaxCodeIdOfKindAsync(
            isKr ? TaxKind.VatExempt : TaxKind.SalesTaxExempt, companyContext.CompanyId, transaction, cancellationToken);
        // SD-BR-033, BC-BR-525: the customer's tax code, or the exempt code for an item that is not taxed
        var defaultTaxCodes = items.Values.ToDictionary(
            i => i.Id, i => SalesOrderDefaults.TaxCode(c.TaxCodeId, exemptCodeId, isKr ? i.VatKind != "EXEMPT" : i.Taxable, null).TaxCodeId ?? 0);
        var dnDt = request.DnDt;
        // BC-BR-549, BC-BR-550, BC-BR-553: a Credit Memo without an original document takes the customer's flag, then the company
        // default; a saved one keeps its own unless the request changes it
        var country = company?.CountryCode ?? CountryProfiles.Us;
        if (!TaxIncludedRules.Allowed(country, request.TaxIncluded == true))
        {
            throw new BadRequestException(TaxIncludedRules.UsCompanyCode);
        }
        var taxIncluded = TaxIncludedRules.Resolve(
            request.TaxIncluded, stored?.TaxIncluded,
            () => TaxIncludedRules.Default(country, [], c.TaxIncluded, company?.TaxIncludedDefault ?? false));
        var rates = await TaxRatesAsync(
            inputs.Select(i => i.Input.TaxCodeId ?? 0).Concat(defaultTaxCodes.Values), dnDt, transaction, cancellationToken);
        var masters = new CreditMemoMasters(
            items.ToDictionary(i => i.Key, i => i.Value.ItemType ?? string.Empty), items.ToDictionary(i => i.Key, i => i.Value.ItemCd),
            rates.Keys.ToHashSet(), defaultTaxCodes);
        var lines = inputs.Select(i => CreditMemoRules.Line(i.Input, i.Seq, masters)).OrderBy(l => l.Seq).ToList();

        var (amounts, totals) = ShipmentInvoice.Calculate(
            [.. lines.Select(l => new ShipmentInvoiceInput(l.Seq, l.DnQty, l.DnPrc, 0m, l.TaxCodeId))],
            currencyCode, exchangeRate, rates, settings, rounder, taxIncluded);
        var bySeq = amounts.Select(CreditMemoRules.Stored).ToDictionary(a => a.Seq);
        var writes = lines.Select(l => new CreditMemoLineSave(
            l.Id, l.Seq, l.ItemId, l.ItemName, CreditMemoRules.Flip(l.DnQty), l.DnPrc, bySeq[l.Seq].DnAmt, l.TaxCodeId, bySeq[l.Seq].SupplyAmt,
            bySeq[l.Seq].TaxAmt)).ToList();
        var storedTotals = CreditMemoRules.Stored(totals);
        CreditMemoRules.EnsureTotal(writes.Count, storedTotals.TotDnAmt);

        var rep = Clean(request.Rep) ?? (stored is null ? Clean(c.Rep) : null);
        if (string.IsNullOrWhiteSpace(rep))
        {
            throw new DomainException(CreditMemoRules.RequiredCode, "rep");
        }
        if (Clean(request.Rep) is null)
        {
            // The customer's rep was not checked before the transaction like a requested one (Common-E-002 when not in use). Only a new
            // Credit Memo takes it, so no row is locked yet
            await codes.EnsureValidAsync(CodeMajors.SalesRep, rep, cancellationToken);
        }
        var header = new CreditMemoSave(
            request.CustomerId, dnDt, currencyCode, exchangeRate, warehouseId, rep, Clean(request.Remarks), CreditMemoRules.Reasons(request.Reasons),
            storedTotals.SupplyAmt, storedTotals.TaxAmt, storedTotals.TotDnAmt, storedTotals.TotBaseAmt, taxIncluded);
        return (header, writes, deleted);
    }

    // BC-BR-412: the request's rate, else 1 for the base currency or the rate of the Credit Memo date
    private async Task<(string CurrencyCode, decimal ExchangeRate)> CurrencyAsync(
        SaveCreditMemoRequest request, string currency, string baseCurrency, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rate = request.ExchangeRate
            ?? (currency == baseCurrency ? 1m : await exchangeRates.DefaultRateAsync(currency, request.DnDt, transaction, cancellationToken))
            ?? throw new DomainException(SalesOrderEntryRules.CurrencyCode, currency, "0");
        return (currency, rate);
    }

    // BC-BR-412: a known currency, rate above zero and 1 for the base currency
    private static void CheckRate(string currencyCode, decimal exchangeRate, ShipmentSettings settings, AmountRounder rounder)
    {
        rounder.DecimalsOf(currencyCode);
        if (exchangeRate <= 0 || (currencyCode == settings.BaseCurrencyCode && exchangeRate != 1m))
        {
            throw new DomainException(SalesOrderEntryRules.CurrencyCode, currencyCode, exchangeRate.ToString(CultureInfo.InvariantCulture));
        }
        ExchangeRate.EnsureDecimals(exchangeRate, "exchangeRate");
    }

    // Base currency, tax unit and the SD rounding mode (BC-BR-424, BC-BR-543), and the currency decimals (BC-BR-421)
    private async Task<(ShipmentSettings Settings, AmountRounder Rounder)> AmountSettingsAsync(
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var sd = (await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken))
            .FirstOrDefault(d => d.Module == DecimalModule.Sd);
        var settings = new ShipmentSettings(
            company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode, company?.TaxCalcMode ?? TaxCalcMode.Document,
            sd is null ? RoundingMode.HalfUp : Rounding.ParseMode(sd.RoundingMode));
        var rounder = new AmountRounder(
            (await localization.FindCurrenciesAsync(transaction, cancellationToken)).Where(x => x.UseYn).Select(x => new Currency(x.CurrencyCode, x.Decimals)));
        return (settings, rounder);
    }

    // BC-BR-541: the rate of each tax code in use on the Credit Memo date (BC-BR-546, BC-BR-547)
    private async Task<IReadOnlyDictionary<long, TaxCodeRate>> TaxRatesAsync(
        IEnumerable<long> taxCodeIds, DateOnly date, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rates = new Dictionary<long, TaxCodeRate>();
        var ids = taxCodeIds.Where(id => id > 0).Distinct().ToList();
        foreach (var code in (await taxes.FindTaxCodesAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).Where(x => x.UseYn))
        {
            rates[code.Id] = await taxRates.GetRateAsync(code, date, transaction, cancellationToken);
        }
        return rates;
    }

    private async Task<CreditMemoDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await memos.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await memos.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var flip = CreditMemoRules.Flip;
        return new CreditMemoDto(
            r.Id, r.DnNo, CreditMemoRules.Status(r.Status, r.TotDnAmt, r.BalAmt), r.CustomerId, r.CustomerName, r.Addr1, r.Addr2, r.City, r.State,
            r.Country, r.ZipCode, r.DnDt, r.CurrencyCode, r.ExchangeRate, r.Rep, r.Remarks, r.Reasons, flip(r.SupplyAmt), flip(r.TaxAmt),
            flip(r.TotDnAmt), flip(r.TotBaseAmt), flip(r.BalAmt), r.TotDnAmt != r.BalAmt, r.MadeByDocument, r.OriginalDnNo,
            [.. lines.Select(l => new CreditMemoLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, flip(l.DnQty), l.DnPrc, flip(l.DnAmt), l.StdPrc, l.TaxCodeId, flip(l.SupplyAmt),
                flip(l.TaxAmt)))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy, r.Restocked, r.TaxIncluded);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
