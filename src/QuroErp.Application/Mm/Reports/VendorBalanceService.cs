using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// The documents of the vendor balance report: supplier invoices and Debit Memos with an invoice date from From to To, not void,
/// of a vendor whose name starts with VNamePrefix (upper case) when set, of one document currency when CurrencyCode is set and of
/// those vendors when VendorIds is set.
/// </summary>
public sealed record VendorBalanceFilter(
    DateOnly From, DateOnly To, string? VNamePrefix, string? CurrencyCode, IReadOnlyList<long>? VendorIds);

/// <summary>Reads of the vendor balance report (MM-UC-016, MM-UC-023). Every read is the signed-in company's.</summary>
public interface IVendorBalanceRepository
{
    /// <summary>The supplier invoices and Debit Memos of the filter with their current paid amount and balance (MM-BR-755).</summary>
    Task<IReadOnlyList<VendorBalanceDocument>> FindDocumentsAsync(
        VendorBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The names of the company's vendors among the ids, by name.</summary>
    Task<IReadOnlyList<string>> FindVendorNamesAsync(
        IReadOnlyList<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Vendor balance report (MM-UC-016) and its detail (MM-UC-023): per document currency and vendor the balance of the open supplier
/// invoices of the period, or per supplier invoice the total, paid and balance with the vendor's running balance, a total per
/// currency and in the base currency (MM-BR-975, MM-BR-978, MM-BR-981). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class VendorBalanceService(
    IVendorBalanceRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The vendors per currency.</summary>
    public async Task<VendorBalanceReportDto<VendorBalanceRowDto>> SummaryAsync(VendorBalanceQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var (documents, baseCurrency, rounder) = await ReadAsync(FilterOf(query, from, to, detail: false), cancellationToken);
        var result = VendorBalanceReport.Summarize(documents, baseCurrency, rounder);
        return new(from, to, baseCurrency,
            [.. result.Rows.Select(r => new VendorBalanceRowDto(r.VendorId, r.VendorName, r.CurrencyCode, r.BalAmt))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The supplier invoices with a balance, of the query's vendors or every vendor of the conditions.</summary>
    public async Task<VendorBalanceReportDto<VendorBalanceDetailRowDto>> DetailAsync(VendorBalanceQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var (documents, baseCurrency, rounder) = await ReadAsync(FilterOf(query, from, to, detail: true), cancellationToken);
        var result = VendorBalanceReport.Detail(documents, baseCurrency, rounder);
        return new(from, to, baseCurrency,
            [.. result.Rows.Select(d => new VendorBalanceDetailRowDto(
                d.DocumentId, d.VendorId, d.VendorName, d.Type, d.InvoiceDt, d.InvoiceNo, d.RefNo, d.DueDt, d.CurrencyCode, Dto(d.Amounts),
                d.RunAmt))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The invoice date period of the query: 120 days before the end to today by default (MM-BR-978, MM-UC-016-T02).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(VendorBalanceQuery query) => VendorBalanceReport.Period(query.FromDt, query.ToDt, clock.Today());

    /// <summary>The distinct vendor ids of the query, or null when it has none.</summary>
    public static IReadOnlyList<long>? VendorIdsOf(VendorBalanceQuery query) =>
        query.VendorIds is { Length: > 0 } ids ? [.. ids.Distinct().Order()] : null;

    private static VendorBalanceFilter FilterOf(VendorBalanceQuery query, DateOnly from, DateOnly to, bool detail) =>
        new(from, to,
            string.IsNullOrWhiteSpace(query.VName) ? null : query.VName.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant(),
            detail ? VendorIdsOf(query) : null);

    private static VendorBalanceAmountsDto Dto(VendorBalanceAmounts a) => new(a.TotAmt, a.ClsAmt, a.BalAmt);

    private static List<VendorBalanceCurrencyTotalDto> Totals(IEnumerable<VendorBalanceCurrencyTotal> totals) =>
        [.. totals.Select(t => new VendorBalanceCurrencyTotalDto(t.CurrencyCode, Dto(t.Amounts)))];

    private async Task<(IReadOnlyList<VendorBalanceDocument>, string, IAmountRounder)> ReadAsync(
        VendorBalanceFilter filter, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var documents = await repository.FindDocumentsAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return (documents, baseCurrency, rounder);
    }
}
