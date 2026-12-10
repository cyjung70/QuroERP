using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The documents of the AR aging report: invoices and Credit Memos dated on or before AsOf, not void, of one document currency when
/// CurrencyCode is set and of one customer when CustomerId is set.
/// </summary>
public sealed record ArAgingFilter(DateOnly AsOf, string? CurrencyCode, long? CustomerId);

/// <summary>Reads of the AR aging report (SD-UC-032, SD-UC-033). Every read is the signed-in company's.</summary>
public interface IArAgingRepository
{
    /// <summary>The invoices and Credit Memos of the filter (SD-BR-801).</summary>
    Task<IReadOnlyList<ArAgingDocument>> FindDocumentsAsync(
        ArAgingFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The clearing lines dated on or before AsOf of those documents: receipt lines, Credit Memos applied to an invoice and a Credit
    /// Memo's own applied amounts (SD-BR-801, SD-BR-257).
    /// </summary>
    Task<IReadOnlyList<ArClearing>> FindClearingsAsync(
        ArAgingFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The customer's name, or null when the company has no such customer.</summary>
    Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// AR aging report (SD-UC-032) and its detail (SD-UC-033): per document currency and customer, or per document, the total,
/// cleared and as-of balance with the aging buckets, a total per currency and in the base currency (SD-BR-801 to SD-BR-803,
/// SD-BR-821). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class ArAgingService(
    IArAgingRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The customers per currency.</summary>
    /// <exception cref="BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ArAgingReportDto<ArAgingRowDto>> SummaryAsync(ArAgingQuery query, CancellationToken cancellationToken)
    {
        var (asOf, days) = ConditionsOf(query);
        var (documents, clearings, baseCurrency, rounder) = await ReadAsync(FilterOf(query, asOf, detail: false), cancellationToken);
        var result = ArAgingReport.Summarize(documents, clearings, asOf, days, baseCurrency, rounder);
        return new(asOf, days, baseCurrency, [.. result.Rows.Select(r => new ArAgingRowDto(r.CustomerId, r.CustomerName, r.CurrencyCode, Dto(r.Amounts)))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The documents with a balance, of one customer or every customer.</summary>
    /// <exception cref="BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<ArAgingReportDto<ArAgingDetailRowDto>> DetailAsync(ArAgingQuery query, CancellationToken cancellationToken)
    {
        var (asOf, days) = ConditionsOf(query);
        var (documents, clearings, baseCurrency, rounder) = await ReadAsync(FilterOf(query, asOf, detail: true), cancellationToken);
        var result = ArAgingReport.Detail(documents, clearings, asOf, days, baseCurrency, rounder);
        return new(asOf, days, baseCurrency,
            [.. result.Rows.Select(d => new ArAgingDetailRowDto(
                d.DocumentId, d.CustomerId, d.CustomerName, d.Type, d.DnNo, d.DnDt, d.DueDt, d.Days, d.CurrencyCode, Dto(d.Amounts)))],
            Totals(result.CurrencyTotals), Dto(result.BaseTotal));
    }

    /// <summary>The as-of date (today by default) and the bucket days (30 by default) of the query (SD-BR-802, SD-BR-803).</summary>
    /// <exception cref="BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public (DateOnly AsOf, int Days) ConditionsOf(ArAgingQuery query) =>
        (query.CurDt ?? clock.Today(),
         ArAgingReport.DaysOf(query.Days)
            ?? throw new BadRequestException(ArAgingReport.DaysOutOfRangeCode, ArAgingReport.MinDays, ArAgingReport.MaxDays));

    // The AR status report (ArStatusService) reads the same documents
    internal static ArAgingFilter FilterOf(ArAgingQuery query, DateOnly asOf, bool detail) =>
        new(asOf, string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant(),
            detail ? query.CustomerId : null);

    private static ArAgingAmountsDto Dto(ArAgingAmounts a) =>
        new(a.ArAmt, a.ClosedAmt, a.BalAmt, a.CurAmt, a.OneAmt, a.TwoAmt, a.ThreeAmt, a.FourAmt);

    private static List<ArAgingCurrencyTotalDto> Totals(IEnumerable<ArAgingCurrencyTotal> totals) =>
        [.. totals.Select(t => new ArAgingCurrencyTotalDto(t.CurrencyCode, Dto(t.Amounts)))];

    internal async Task<(IReadOnlyList<ArAgingDocument>, IReadOnlyList<ArClearing>, string, IAmountRounder)> ReadAsync(
        ArAgingFilter filter, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var documents = await repository.FindDocumentsAsync(filter, companyId, tx, cancellationToken);
        var clearings = documents.Count == 0 ? [] : await repository.FindClearingsAsync(filter, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return (documents, clearings, baseCurrency, rounder);
    }
}
