using System.Data;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Codes;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Domain.Sd.Quotations;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Application.Common.Validation;
using FieldRules = QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Sd.Quotations;

/// <summary>
/// Quotations (SD-UC-053): list, find, save, delete, lost and reopen. A quotation is computed like a sales order (SD-BR-651) and
/// moves no stock. Every write locks the header row and checks updatedAt (409). Items, prices, discount rates and tax codes are read
/// through the sales order repository, so both documents default and compute their lines the same way.
/// </summary>
public sealed class QuotationService(
    IQuotationRepository quotations,
    ISalesOrderRepository salesOrders,
    ICustomerRepository customers,
    ITaxRepository taxes,
    ITaxRateProvider taxRates,
    ILocalizationRepository localization,
    IBusinessPlaceRepository businessPlaces,
    ExchangeRateService exchangeRates,
    DocumentNumberService numbers,
    ICodeValidator codes,
    IBusinessClock clock,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <summary>The quotation does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<QuotationSummaryDto>> SearchAsync(QuotationSearchQuery query, CancellationToken cancellationToken)
    {
        var today = clock.Today();
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await quotations.SearchAsync(query, today, QuotationRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new QuotationSummaryDto(
            r.Id, r.QuotationNo, Visible(r, today), r.QuotationDt, r.ValidTo, r.CustomerId, r.CustomerName, r.CurrencyCode, r.TotAmt))];
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<QuotationDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves a new OP quotation with the next number of the quotation date's month (SD-BR-652).</summary>
    /// <exception cref="DomainException">SD-E-653; the sales order line checks (SD-BR-651): SD-E-001, 002, 004, 031, 404; Common-E-002, 005, 006; BC-E-412, BC-E-423.</exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place; BC-E-549 a VAT included quotation of a US company.</exception>
    public async Task<QuotationDto> CreateAsync(SaveQuotationRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        // BC-BR-545: the tax amount is calculated, never sent
        DocumentValidation.EnsureNotEntered(FieldRules.QuotationRules.Set, request, request.Lines);
        await EnsureCodesAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var write = await PrepareAsync(request, stored: null, uow.Transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var no = await numbers.NextAsync(DocumentNumberFormat.Quotation, request.QuotationDt, user, uow.Transaction, cancellationToken);
        var id = await quotations.InsertAsync(no, businessPlaceId, write, user, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves an OP or EX quotation (SD-BR-656). Converted lines stay with at least their converted quantity.</summary>
    /// <exception cref="DomainException">SD-E-656 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<QuotationDto> UpdateAsync(long id, SaveQuotationRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureCodesAsync(request, cancellationToken);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, request.UpdatedAt ?? default, uow.Transaction, cancellationToken);
        // BC-BR-545: the tax amount is calculated, never sent
        DocumentValidation.EnsureNotEntered(FieldRules.QuotationRules.Set, request, request.Lines);
        var lines = await quotations.FindLinesAsync(id, forUpdate: true, companyContext.CompanyId, uow.Transaction, cancellationToken);
        QuotationRules.EnsureEditable(Visible(row, lines), row.QuotationNo);
        var write = await PrepareAsync(request, row, uow.Transaction, cancellationToken);
        QuotationRules.EnsureLineChanges(
            [.. lines.Select(l => new QuotationStoredLine(l.Id, l.ItemId, l.Qty, l.ConvertedQty))],
            [.. write.Lines.Select(l => new QuotationRequestLine(l.Id, l.ItemId, l.SoQty))],
            write.CustomerId != row.CustomerId || write.CurrencyCode != row.CurrencyCode, row.QuotationNo);
        if (!await quotations.UpdateAsync(id, write, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <exception cref="DomainException">SD-E-656 when the quotation is not OP or EX, or has converted lines.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        var lines = await quotations.FindLinesAsync(id, forUpdate: true, companyContext.CompanyId, uow.Transaction, cancellationToken);
        QuotationRules.EnsureDeletable(
            Visible(row, lines), lines.Select(l => new QuotationStoredLine(l.Id, l.ItemId, l.Qty, l.ConvertedQty)), row.QuotationNo);
        if (!await quotations.DeleteAsync(id, updatedAt, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>SD-BR-655: an OP quotation becomes lost with the reason.</summary>
    /// <exception cref="DomainException">SD-E-655 for a CV or LO quotation; Common-E-005 without a reason.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<QuotationDto> MarkLostAsync(long id, MarkQuotationLostRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, request.UpdatedAt, uow.Transaction, cancellationToken);
        var lines = await quotations.FindLinesAsync(id, forUpdate: true, companyContext.CompanyId, uow.Transaction, cancellationToken);
        QuotationRules.EnsureCanMarkLost(Visible(row, lines), request.Reason, row.QuotationNo);
        if (!await quotations.SetStatusAsync(
                id, QuotationStatus.Lost, request.Reason!.Trim(), row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>SD-BR-655: a lost quotation goes back to OP; the reason is cleared.</summary>
    /// <exception cref="DomainException">SD-E-655 when the quotation is not lost.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<QuotationDto> ReopenAsync(long id, ReopenQuotationRequest request, string user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, request.UpdatedAt, uow.Transaction, cancellationToken);
        var lines = await quotations.FindLinesAsync(id, forUpdate: true, companyContext.CompanyId, uow.Transaction, cancellationToken);
        QuotationRules.EnsureCanReopen(row.Status, Visible(row, lines), row.QuotationNo);
        if (!await quotations.SetStatusAsync(
                id, QuotationStatus.Open, null, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    private async Task EnsureCodesAsync(SaveQuotationRequest r, CancellationToken cancellationToken) =>
        await codes.EnsureValidAsync(CodeMajors.State, Clean(r.ShipState)?.ToUpperInvariant(), cancellationToken);

    private async Task<QuotationRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await quotations.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    // Applies the defaults, reads the masters and lets the Domain check and compute (SD-BR-651, SD-BR-653)
    private async Task<QuotationWrite> PrepareAsync(
        SaveQuotationRequest request, QuotationRow? stored, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (request.CustomerId <= 0)
        {
            throw new DomainException(SalesOrderEntryRules.RequiredCode, "customerId");
        }
        var customer = await customers.FindAsync(request.CustomerId, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(SalesOrderEntryRules.NotFoundCode, request.CustomerId);
        var c = customer.Fields;
        var validTo = request.ValidTo ?? QuotationRules.DefaultValidTo(request.QuotationDt);
        QuotationRules.EnsureValidTo(request.QuotationDt, validTo);

        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        // BC-BR-424: amounts and tax use the SD module rounding mode; HALF_UP when the setting row is missing
        var decimalSettings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, transaction, cancellationToken);
        var sd = decimalSettings.FirstOrDefault(d => d.Module == DecimalModule.Sd);
        var settings = new SalesOrderSettings(
            baseCurrency, company?.TaxCalcMode ?? TaxCalcMode.Document, sd is null ? RoundingMode.HalfUp : Rounding.ParseMode(sd.RoundingMode));

        var currency = Clean(request.CurrencyCode)?.ToUpperInvariant() ?? stored?.CurrencyCode ?? Clean(c.CurrencyCode) ?? baseCurrency;
        var rate = request.ExchangeRate
            ?? (stored is not null && stored.CurrencyCode == currency ? stored.ExchangeRate : (decimal?)null)
            ?? (currency == baseCurrency ? 1m : await exchangeRates.DefaultRateAsync(currency, request.QuotationDt, transaction, cancellationToken))
            ?? throw new DomainException(SalesOrderEntryRules.CurrencyCode, currency, "0");
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        var rounder = new AmountRounder(currencies.Where(x => x.UseYn).Select(x => new Currency(x.CurrencyCode, x.Decimals)));
        // SD-BR-031 for the rate; the currency may change until a line is converted (SD-BR-656, checked by the caller)
        SalesOrderEntryRules.EnsureCurrency(currency, rate, previousCurrencyCode: null, settings, rounder);
        var shipTo = ShipTo(request, stored is null ? c : null);

        // BC-BR-549, BC-BR-550: the sent flag, else the saved quotation's, else the customer's, else the company default. US is always false
        var country = company?.CountryCode ?? CountryProfiles.Us;
        if (!TaxIncludedRules.Allowed(country, request.TaxIncluded == true))
        {
            throw new BadRequestException(TaxIncludedRules.UsCompanyCode);
        }
        var taxIncluded = TaxIncludedRules.Resolve(
            request.TaxIncluded, stored?.TaxIncluded,
            () => TaxIncludedRules.Default(country, [], c.TaxIncluded, company?.TaxIncludedDefault ?? false));

        var context = await LineContextAsync(customer, shipTo.ShipState, request.QuotationDt, company?.CountryCode, transaction, cancellationToken);
        var items = (await salesOrders.FindItemsByIdAsync(
                [.. request.Lines.Select(l => l.ItemId).Distinct()], context.PriceLevel, companyContext.CompanyId, transaction, cancellationToken))
            .ToDictionary(i => i.Id);
        // MM-BR-809: a new line takes only an item in use
        Item.EnsureSelectable(request.Lines.Where(l => l.Id is null)
            .Select(l => items.GetValueOrDefault(l.ItemId)).OfType<SalesOrderItemRow>().Select(i => (i.ItemCd, i.ValidFlag)));
        var drafts = request.Lines.Select(l =>
        {
            var item = items.GetValueOrDefault(l.ItemId);
            var dcCd = l.DcCd is null ? (l.Id is null ? context.DiscountCode : null) : Clean(l.DcCd);
            return new SalesOrderLineInput(
                l.Id, l.ItemId, Clean(l.ItemName), l.Qty ?? SalesOrderDefaults.Qty, l.Prc ?? SalesOrderDefaults.UnitPrice(item?.LevelPrc, item?.StdPrc),
                dcCd, l.TaxCodeId ?? (item is null ? context.CustomerTaxCodeId : context.TaxCode(item)) ?? 0);
        }).ToList();

        var rates = new Dictionary<long, TaxCodeRate>();
        foreach (var code in (await taxes.FindTaxCodesAsync([.. drafts.Select(l => l.TaxCodeId).Distinct()], companyContext.CompanyId, transaction, cancellationToken)).Where(x => x.UseYn))
        {
            rates[code.Id] = await taxRates.GetRateAsync(code, request.QuotationDt, transaction, cancellationToken);
        }
        // BC-BR-423, BC-BR-425, BC-BR-429: the document currency's country decides the unit price decimals
        var decimalPolicy = new DecimalPolicy(
            country,
            decimalSettings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            (await localization.FindCountryDecimalsAsync(transaction, cancellationToken)).Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)),
            currencies.ToDictionary(x => x.CurrencyCode, x => x.CountryCode));
        // BC-BR-552: price levels and standard prices exclude VAT, so a defaulted price on a VAT included quotation gets the line's VAT
        var lines = drafts.Select((l, i) => request.Lines[i].Prc is null && taxIncluded && rates.TryGetValue(l.TaxCodeId, out var taxRate)
            ? l with
            {
                SoPrc = TaxIncludedRules.DefaultPrice(
                    l.SoPrc, taxRate.Rate, taxIncluded, decimalPolicy.UnitPriceDecimalsOf(DecimalModule.Sd, currency)),
            }
            : l).ToList();
        var masters = new SalesOrderMasters(items.ToDictionary(i => i.Key, i => i.Value.ItemType ?? string.Empty), context.DiscountRates, rates);
        var (computed, totals) = SalesOrderEntryRules.CalculateLines(currency, rate, lines, masters, settings, rounder, decimalPolicy, taxIncluded);
        return new QuotationWrite(
            request.CustomerId, request.QuotationDt, validTo, currency, rate, shipTo, Clean(request.Remarks), totals, computed, taxIncluded);
    }

    // The request's ship-to; a new quotation whose ship-to is all empty takes the customer's (customer is null on update)
    private static QuotationShipTo ShipTo(SaveQuotationRequest r, CustomerFields? customer)
    {
        var shipTo = new QuotationShipTo(
            Clean(r.ShipName), Clean(r.ShipAddr1), Clean(r.ShipAddr2), Clean(r.ShipCity), Clean(r.ShipState)?.ToUpperInvariant(), Clean(r.ShipZipCode),
            Clean(r.ShipCountry), Clean(r.ShipPhone));
        if (customer is null || shipTo != new QuotationShipTo(null, null, null, null, null, null, null, null))
        {
            return shipTo;
        }
        return new QuotationShipTo(
            Clean(customer.ShipName), Clean(customer.ShipAddr1), Clean(customer.ShipAddr2), Clean(customer.ShipCity), Clean(customer.ShipState),
            Clean(customer.ShipZipCode), Clean(customer.ShipCountry), Clean(customer.ShipPhone));
    }

    // What line defaults need from the customer and masters (SD-BR-033, 401, 405, BC-BR-525, BC-BR-542), as on a sales order
    private async Task<LineContext> LineContextAsync(
        CustomerRow customer, string? shipState, DateOnly quotationDt, string? country, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var c = customer.Fields;
        var discountRates = await salesOrders.FindDiscountRatesAsync(companyContext.CompanyId, transaction, cancellationToken);
        var isKr = country == CountryProfiles.Kr;
        var exemptCodeId = await salesOrders.FindTaxCodeIdOfKindAsync(
            isKr ? TaxKind.VatExempt : TaxKind.SalesTaxExempt, companyContext.CompanyId, transaction, cancellationToken);
        TaxExemptionDefault? exemption = null;
        if (!isKr && shipState is not null)
        {
            var certificates = await taxes.FindExemptionsAsync(customer.Id, shipState, companyContext.CompanyId, transaction, cancellationToken);
            exemption = TaxExemptionDefault.For(
                certificates.Select(x => new TaxExemptionCertificate(x.CertificateNo, x.StateCode, x.ValidTo)), shipState, quotationDt);
        }
        return new LineContext(
            Clean(c.PriceLevel), discountRates, SalesOrderDefaults.DiscountCode(c.DcStatus, discountRates), c.TaxCodeId, exemptCodeId, exemption, isKr);
    }

    private async Task<QuotationDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await quotations.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await quotations.FindLinesAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken);
        var s = r.ShipTo;
        return new QuotationDto(
            r.Id, r.QuotationNo, Visible(r, lines), r.CustomerId, r.CustomerName, r.QuotationDt, r.ValidTo, r.CurrencyCode, r.ExchangeRate,
            r.TaxIncluded, r.LostReason, s.ShipName, s.ShipAddr1, s.ShipAddr2, s.ShipCity, s.ShipState, s.ShipZipCode, s.ShipCountry, s.ShipPhone,
            r.Remarks, r.DcStatus, r.SupplyAmt, r.TaxAmt, r.TotAmt, r.TotBaseAmt, lines.Any(l => l.ConvertedQty > 0),
            [.. lines.Select(l => new QuotationLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.Qty, l.Prc, l.Amt, l.DcCd, l.DcRate, l.StdPrc, l.TaxCodeId, l.SupplyAmt,
                l.TaxAmt, l.ConvertedQty, QuotationConversion.RemainingQty(l.Qty, l.ConvertedQty)))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    // SD-BR-654 from the header row alone (the list): AllConverted stands for the lines
    private static string Visible(QuotationRow row, DateOnly today) =>
        row.AllConverted
            ? QuotationStatus.Converted
            : QuotationRules.VisibleStatus(row.Status, [], row.ValidTo, today);

    private string Visible(QuotationRow row, IReadOnlyList<QuotationLineRow> lines) =>
        QuotationRules.VisibleStatus(row.Status, [.. lines.Select(l => new QuotationLineQty(l.Qty, l.ConvertedQty))], row.ValidTo, clock.Today());

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record LineContext(
        string? PriceLevel, IReadOnlyDictionary<string, decimal> DiscountRates, string? DiscountCode, long? CustomerTaxCodeId,
        long? ExemptTaxCodeId, TaxExemptionDefault? Exemption, bool IsKr)
    {
        public long? TaxCode(SalesOrderItemRow item) => SalesOrderDefaults.TaxCode(
            CustomerTaxCodeId, ExemptTaxCodeId, IsKr ? item.VatKind != "EXEMPT" : item.Taxable, Exemption).TaxCodeId;
    }
}
