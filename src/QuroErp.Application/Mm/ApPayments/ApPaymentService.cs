using System.Data;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Confirm;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Bc.BusinessPlaces;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.ApPayments;

namespace QuroErp.Application.Mm.ApPayments;

/// <summary>
/// AP payments (MM-UC-020): list, find, save, delete and the invoices to pay. One save is one transaction: header, number
/// (MM-BR-951), line seqs (MM-BR-963), the invoices' balance and paid amount (MM-BR-955) and the total (MM-BR-957). A write locks
/// the payment row first and then the invoices in id order, so two payments of one invoice wait for each other.
/// </summary>
public sealed class ApPaymentService(
    IApPaymentRepository payments,
    ICodeRepository codes,
    ILocalizationRepository localization,
    IExchangeRateRepository exchangeRates,
    IBusinessPlaceRepository businessPlaces,
    DocumentNumberService numbers,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IPostingEventPublisher posting,
    IDocumentConfirmRepository confirms)
{
    /// <summary>The payment does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<IReadOnlyList<ApPaymentSummaryDto>> SearchAsync(ApPaymentSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await payments.SearchAsync(query, ApPaymentRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ApPaymentDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>MM-BR-961: the vendor's invoices and Debit Memos with a balance, by due date.</summary>
    public async Task<IReadOnlyList<OpenSupplierInvoiceDto>> OpenInvoicesAsync(
        long vendorId, string? currencyCode, long? excludePaymentId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await payments.FindOpenInvoicesAsync(
            vendorId, Clean(currencyCode)?.ToUpperInvariant(), excludePaymentId, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>Saves a new payment with the next CP number of the payment date's month (MM-BR-951).</summary>
    /// <exception cref="DomainException">
    /// MM-E-952, 953, 954, 955, 957, 958, 964; Common-E-006 for a vendor or invoice not in the company; BC-E-412, BC-E-423,
    /// SD-E-907.
    /// </exception>
    /// <exception cref="BadRequestException">400 BC-E-321 when there is no default business place.</exception>
    public async Task<ApPaymentDto> CreateAsync(SaveApPaymentRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var save = await PrepareAsync(request, stored: null, storedLines: [], transaction, cancellationToken);
        // BC-BR-321: a new document belongs to the default business place; the screen does not choose it
        var businessPlaceId = await businessPlaces.FindDefaultIdAsync(companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new BadRequestException(BusinessPlaceRules.NotFoundCode);
        var clsApNo = await numbers.NextAsync(ApPaymentRules.NumberFormat, save.Write.Header.ClsDt, user, transaction, cancellationToken);
        var id = await payments.InsertAsync(clsApNo, businessPlaceId, save.Write, user, companyContext.CompanyId, transaction, cancellationToken);
        await ApplyAsync(id, save, [], user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        await posting.PublishAllAsync([ApPaymentPosting.Event(PostingEventTypes.PaymentPosted, dto, dto.ClsDt)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Changes the header, adds lines and deletes the lines left out, giving their amount back to the invoices (MM-BR-955,
    /// MM-BR-956). The line dates follow the payment date (MM-BR-960).
    /// </summary>
    /// <exception cref="DomainException">MM-E-956, 964, 966 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<ApPaymentDto> UpdateAsync(long id, SaveApPaymentRequest request, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        var row = await LockAsync(id, request.UpdatedAt ?? default, transaction, cancellationToken);
        var lines = await payments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var save = await PrepareAsync(request, row, lines, transaction, cancellationToken);
        if (!await payments.UpdateAsync(id, save.Write, row.UpdatedAt, user, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var keptIds = save.Lines.Where(l => l.Id is not null).Select(l => l.Id!.Value).ToHashSet();
        await ApplyAsync(id, save, [.. lines.Where(l => !keptIds.Contains(l.Id)).Select(l => l.Id)], user, transaction, cancellationToken);
        var dto = await ReadAsync(id, transaction, cancellationToken);
        // posting-events.md: the document as it was is reversed, then the document as saved is posted
        await posting.PublishAllAsync(
            [ApPaymentPosting.Event(PostingEventTypes.PaymentReversed, before, before.ClsDt), ApPaymentPosting.Event(PostingEventTypes.PaymentPosted, dto, dto.ClsDt)],
            user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Deletes the payment; every line gives its amount back to its invoice first (MM-BR-959).</summary>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var transaction = uow.Transaction;
        await LockAsync(id, updatedAt, transaction, cancellationToken);
        var before = await ReadAsync(id, transaction, cancellationToken);
        var stored = (await payments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken)).Select(l => l.ToStored()).ToList();
        var invoices = await LockInvoicesAsync(stored.Select(l => l.SupplierInvoiceId), transaction, cancellationToken);
        await payments.UpdateInvoicesAsync(ApPaymentRules.Reverse(stored, invoices), user, companyContext.CompanyId, transaction, cancellationToken);
        if (!await payments.DeleteAsync(id, updatedAt, companyContext.CompanyId, transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await posting.PublishAllAsync([ApPaymentPosting.Event(PostingEventTypes.PaymentReversed, before, before.ClsDt)], user, transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    private async Task<ApPaymentRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await payments.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    private async Task<IReadOnlyDictionary<long, PaymentInvoice>> LockInvoicesAsync(
        IEnumerable<long> ids, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await payments.LockInvoicesAsync([.. ids.Distinct()], companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(i => i.Id);

    // Applies the defaults (currency, rate, BC-BR-421 rounding), checks the header, locks the invoices and lets the Domain check
    // the lines and compute the invoices' new balances
    private async Task<PreparedSave> PrepareAsync(
        SaveApPaymentRequest request, ApPaymentRow? stored, IReadOnlyList<ApClearRow> storedLines, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (request.VendorId <= 0)
        {
            throw new DomainException(ApPaymentRules.RequiredCode, "vendorId");
        }
        var vendor = await payments.FindVendorAsync(request.VendorId, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new DomainException(ApPaymentRules.NotFoundCode, request.VendorId);
        var (baseCurrency, rounder) = await AmountsAsync(transaction, cancellationToken);
        var currencyCode = Clean(request.CurrencyCode)?.ToUpperInvariant() ?? stored?.CurrencyCode ?? Clean(vendor.CurrencyCode) ?? baseCurrency;
        var exchangeRate = request.ExchangeRate
            ?? (stored is not null && stored.CurrencyCode == currencyCode && stored.ClsDt == request.ClsDt
                ? stored.ExchangeRate
                : await DefaultRateAsync(currencyCode, baseCurrency, request.ClsDt, transaction, cancellationToken));
        var payMethod = Clean(request.PayMethod)?.ToUpperInvariant();
        var header = new ApPaymentHeader(
            request.VendorId, request.ClsDt, payMethod, currencyCode, exchangeRate, Clean(request.RefNo)?.ToUpperInvariant(),
            request.PayAmt, Clean(request.Remarks));
        if (stored is not null)
        {
            ApPaymentRules.EnsureHeaderChange(stored.ClsApNo, stored.VendorId ?? 0, stored.CurrencyCode, storedLines.Count > 0, header);
        }
        // BC-BR-421: amounts in the document currency's decimals; BC-E-412 for an unknown currency
        header = header with { PayAmt = rounder.Round(request.PayAmt, currencyCode) };
        var payMethodInUse = payMethod is not null
            && await codes.ExistsActiveAsync(ApPaymentRules.PaymentMethodMajor, payMethod, companyContext.CompanyId, transaction, cancellationToken);
        ApPaymentRules.CheckHeader(header, payMethodInUse, baseCurrency);

        var lines = request.Lines.Select(l => new ApClearInput(l.Id, l.SupplierInvoiceId, rounder.Round(l.ClsAmt, currencyCode))).ToList();
        // BC-BR-603: only confirmed invoices are paid
        DocumentConfirmRules.EnsureNoDraft(await confirms.FindDraftNosAsync(
            ConfirmDocument.SupplierInvoice, [.. lines.Where(l => l.Id is null).Select(l => l.SupplierInvoiceId)], companyContext.CompanyId,
            transaction, cancellationToken));
        var invoices = await LockInvoicesAsync(
            storedLines.Select(l => l.SupplierInvoiceId).Concat(lines.Where(l => l.Id is null).Select(l => l.SupplierInvoiceId)), transaction,
            cancellationToken);
        var calculation = ApPaymentRules.Calculate(header, [.. storedLines.Select(l => l.ToStored())], lines, invoices, baseCurrency, rounder);
        return new PreparedSave(new ApPaymentWrite(header, calculation.TotalAmt), calculation.Lines, calculation.Invoices);
    }

    // The lines and the invoices they change, in the payment's transaction (MM-BR-955, MM-BR-960)
    private async Task ApplyAsync(
        long id, PreparedSave save, IReadOnlyCollection<long> deletedLineIds, string user, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        await payments.WriteLinesAsync(
            id, save.Write.Header.ClsDt, save.Lines, deletedLineIds, user, companyContext.CompanyId, transaction, cancellationToken);
        await payments.UpdateInvoicesAsync(save.Invoices, user, companyContext.CompanyId, transaction, cancellationToken);
    }

    // BC-BR-412: the base currency is 1, otherwise the latest rate on or before the payment date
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

    private async Task<ApPaymentDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await payments.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await payments.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        return new ApPaymentDto(
            r.Id, r.ClsApNo, r.VendorId, r.VendorName, r.ClsDt, r.PayMethod, r.CurrencyCode, r.ExchangeRate, r.RefNo, r.PayAmt, r.TotalAmt,
            r.PayAmt - r.TotalAmt, r.Remarks,
            [.. lines.Select(l => new ApPaymentLineDto(
                l.Id, l.Seq, l.SupplierInvoiceId, l.InvoiceNo, l.Type, l.InvoiceDt, l.DueDt, l.RefNo, l.TotAmt, l.BalAmt, l.ClsAmt, l.FxDiffBaseAmt))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A checked save: what to write, every line with its computed values and the invoices it changes.</summary>
    private sealed record PreparedSave(ApPaymentWrite Write, IReadOnlyList<ApClear> Lines, IReadOnlyList<InvoicePayment> Invoices);
}
