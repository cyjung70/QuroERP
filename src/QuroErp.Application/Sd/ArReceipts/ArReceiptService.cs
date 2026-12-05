using System.Data;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.ArReceipts;

namespace QuroErp.Application.Sd.ArReceipts;

/// <summary>
/// AR receipts (SD-UC-029): list, find, save, delete and the invoices to receive. One save is one transaction: header, number
/// (SD-BR-701), line seqs (SD-BR-713), the invoices' balance and status (SD-BR-705, SD-BR-712) and the totals (SD-BR-707). A write
/// locks the receipt row first and then the invoices in id order, so two receipts of one invoice wait for each other.
/// </summary>
public sealed class ArReceiptService(
    IArReceiptRepository receipts,
    ICodeRepository codes,
    ILocalizationRepository localization,
    IExchangeRateRepository exchangeRates,
    IBusinessPlaceRepository businessPlaces,
    DocumentNumberService numbers,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting)
{
    /// <summary>The receipt does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<ArReceiptSummaryDto>> SearchAsync(ArReceiptSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await receipts.SearchAsync(query, ArReceiptRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ArReceiptDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>SD-BR-711, SD-BR-721: the customer's invoices with a balance, by invoice date.</summary>
    public async Task<IReadOnlyList<OpenSalesInvoiceDto>> OpenInvoicesAsync(
        long customerId, string? currencyCode, long? excludeReceiptId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await receipts.FindOpenInvoicesAsync(
            customerId, Clean(currencyCode)?.ToUpperInvariant(), excludeReceiptId, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>Saves a new receipt with the next CR number of the receipt date's month (SD-BR-701).</summary>
    /// <exception cref="DomainException">
    /// SD-E-702, 703, 704, 705, 708, 721; Common-E-006 for a customer or invoice not in the company; BC-E-412, BC-E-423,
    /// SD-E-907.
    /// </exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    public async Task<ArReceiptDto> CreateAsync(SaveArReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var save = await PrepareAsync(request, stored: null, storedLines: [], transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place; the screen does not choose it
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var clsArNo = await numbers.NextAsync(ArReceiptRules.NumberFormat, save.Write.Header.ClsDt, user, transaction, cancellationToken);
        var id = await receipts.InsertAsync(clsArNo, businessPlaceId, save.Write, user, companyContext.CompanyId, transaction, cancellationToken);
        await ApplyAsync(id, save, [], user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        await posting.PublishAllAsync([ArReceiptPosting.Event(PostingEventTypes.ReceiptPosted, dto, dto.ClsDt)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Changes the header, adds lines and deletes the lines left out, giving their amount and discount back to the invoices
    /// (SD-BR-705, SD-BR-706). The line dates follow the receipt date (SD-BR-710).
    /// </summary>
    /// <exception cref="DomainException">SD-E-706, 714, 721 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ArReceiptDto> UpdateAsync(long id, SaveArReceiptRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, transaction, cancellationToken);
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var save = await PrepareAsync(request, row, lines, transaction, cancellationToken);
        if (!await receipts.UpdateAsync(id, save.Write, row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var keptIds = save.Lines.Where(l => l.Id is not null).Select(l => l.Id!.Value).ToHashSet();
        await ApplyAsync(id, save, [.. lines.Where(l => !keptIds.Contains(l.Id)).Select(l => l.Id)], user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md: the document as it was is reversed, then the document as saved is posted
        await posting.PublishAllAsync(
            [ArReceiptPosting.Event(PostingEventTypes.ReceiptReversed, before, before.ClsDt), ArReceiptPosting.Event(PostingEventTypes.ReceiptPosted, dto, dto.ClsDt)],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Deletes the receipt; every line gives its amount and discount back to its invoice first (SD-BR-709).</summary>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        await LockAsync(id, updatedAt, transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var stored = (await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken)).Select(l => l.ToStored()).ToList();
        var invoices = await LockInvoicesAsync(stored.Select(l => l.SalesInvoiceId), transaction, cancellationToken);
        await receipts.UpdateInvoicesAsync(ArReceiptRules.Reverse(stored, invoices), user, companyContext.CompanyId, transaction, cancellationToken);
        if (!await receipts.DeleteAsync(id, updatedAt, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await posting.PublishAllAsync([ArReceiptPosting.Event(PostingEventTypes.ReceiptReversed, before, before.ClsDt)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    private async Task<ArReceiptRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await receipts.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    private async Task<IReadOnlyDictionary<long, ReceiptInvoice>> LockInvoicesAsync(
        IEnumerable<long> ids, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await receipts.LockInvoicesAsync([.. ids.Distinct()], companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(i => i.Id);

    // Applies the defaults (currency, rate, BC-BR-421 rounding), checks the header, locks the invoices and lets the Domain check
    // the lines and compute the invoices' new balances
    private async Task<PreparedSave> PrepareAsync(
        SaveArReceiptRequest request, ArReceiptRow? stored, IReadOnlyList<ArClearRow> storedLines, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (request.CustomerId <= 0)
        {
            throw new DomainException(ArReceiptRules.RequiredCode, "customerId");
        }
        var customer = await receipts.FindCustomerAsync(request.CustomerId, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(ArReceiptRules.NotFoundCode, request.CustomerId);
        var (baseCurrency, rounder) = await AmountsAsync(transaction, cancellationToken);
        var currencyCode = Clean(request.CurrencyCode)?.ToUpperInvariant() ?? stored?.CurrencyCode ?? Clean(customer.CurrencyCode) ?? baseCurrency;
        var exchangeRate = request.ExchangeRate
            ?? (stored is not null && stored.CurrencyCode == currencyCode && stored.ClsDt == request.ClsDt
                ? stored.ExchangeRate
                : await DefaultRateAsync(currencyCode, baseCurrency, request.ClsDt, transaction, cancellationToken));
        var payMethod = Clean(request.PayMethod)?.ToUpperInvariant();
        var header = new ArReceiptHeader(
            request.CustomerId, request.ClsDt, payMethod, currencyCode, exchangeRate, Clean(request.RefNo)?.ToUpperInvariant(),
            request.ReceiveAmt, Clean(request.Remarks));
        if (stored is not null)
        {
            ArReceiptRules.EnsureHeaderChange(stored.ClsArNo, stored.CustomerId ?? 0, stored.CurrencyCode, storedLines.Count > 0, header);
        }
        // BC-BR-421: amounts in the document currency's decimals; BC-E-412 for an unknown currency
        header = header with { ReceiveAmt = rounder.Round(request.ReceiveAmt, currencyCode) };
        var payMethodInUse = payMethod is not null
            && await codes.ExistsActiveAsync(ArReceiptRules.PaymentMethodMajor, payMethod, companyContext.CompanyId, transaction, cancellationToken);
        ArReceiptRules.CheckHeader(header, payMethodInUse, baseCurrency);

        var lines = request.Lines
            .Select(l => new ArClearInput(l.Id, l.SalesInvoiceId, rounder.Round(l.ClsAmt, currencyCode), rounder.Round(l.DcAmt, currencyCode)))
            .ToList();
        var invoices = await LockInvoicesAsync(
            storedLines.Select(l => l.SalesInvoiceId).Concat(lines.Where(l => l.Id is null).Select(l => l.SalesInvoiceId)), transaction,
            cancellationToken);
        var calculation = ArReceiptRules.Calculate(header, [.. storedLines.Select(l => l.ToStored())], lines, invoices, baseCurrency, rounder);
        return new PreparedSave(new ArReceiptWrite(header, calculation.TotalAmt, calculation.DcAmt), calculation.Lines, calculation.Invoices);
    }

    // The lines and the invoices they change, in the receipt's transaction (SD-BR-705, SD-BR-710)
    private async Task ApplyAsync(
        long id, PreparedSave save, IReadOnlyCollection<long> deletedLineIds, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        await receipts.WriteLinesAsync(
            id, save.Write.Header.ClsDt, save.Lines, deletedLineIds, user, companyContext.CompanyId, transaction, cancellationToken);
        await receipts.UpdateInvoicesAsync(save.Invoices, user, companyContext.CompanyId, transaction, cancellationToken);
    }

    // BC-BR-412: the base currency is 1, otherwise the latest rate on or before the receipt date
    private async Task<decimal> DefaultRateAsync(
        string currencyCode, string baseCurrency, DateOnly clsDt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var latest = currencyCode == baseCurrency
            ? null
            : await exchangeRates.FindLatestAsync(currencyCode, clsDt, companyContext.CompanyId, transaction, cancellationToken);
        return ExchangeRateRules.DefaultRate(currencyCode, baseCurrency, latest)
            ?? throw new DomainException(
                ExchangeRateRules.InvalidCode, clsDt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), currencyCode);
    }

    // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
    private async Task<(string BaseCurrency, IAmountRounder Rounder)> AmountsAsync(IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var company = await localization.FindCompanyAsync(companyContext.CompanyId, transaction, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(transaction, cancellationToken);
        return (company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode,
            new AmountRounder(currencies.Where(c => c.UseYn).Select(c => new Currency(c.CurrencyCode, c.Decimals))));
    }

    private async Task<ArReceiptDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await receipts.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await receipts.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        return new ArReceiptDto(
            r.Id, r.ClsArNo, r.CustomerId, r.CustomerName, r.ClsDt, r.PayMethod, r.CurrencyCode, r.ExchangeRate, r.RefNo, r.ReceiveAmt,
            r.TotalAmt, r.DcAmt, r.ReceiveAmt - r.TotalAmt, r.Remarks,
            [.. lines.Select(l => new ArReceiptLineDto(
                l.Id, l.Seq, l.SalesInvoiceId, l.DnNo, l.DnDt, l.DueDt, l.TotDnAmt, l.BalAmt, l.ClsAmt, l.CreditAmt, l.DcAmt, l.FxDiffBaseAmt))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A checked save: what to write, every line with its computed values and the invoices it changes.</summary>
    private sealed record PreparedSave(ArReceiptWrite Write, IReadOnlyList<ArClear> Lines, IReadOnlyList<InvoiceReceipt> Invoices);
}
