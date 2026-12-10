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
/// The Credit Memos of the Credit Memo reason report: Credit Memo date from From to To, not void, the customer name starting with
/// CNamePrefix (upper case).
/// </summary>
public sealed record CreditMemoReasonFilter(DateOnly From, DateOnly To, string? CNamePrefix);

/// <summary>Reads of the Credit Memo reason report (SD-UC-010). Every read is the signed-in company's.</summary>
public interface ICreditMemoReasonRepository
{
    /// <summary>The Credit Memos of the filter (SD-BR-964).</summary>
    Task<IReadOnlyList<CreditMemoReasonMemo>> FindMemosAsync(
        CreditMemoReasonFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Credit Memo reason report (SD-UC-010): per customer the number of Credit Memos with each reason and their supply amount in the
/// base currency (SD-BR-964, SD-BR-208, SD-BR-981). Read only. The screen, PDF and Excel use these rows.
/// </summary>
public sealed class CreditMemoReasonService(
    ICreditMemoReasonRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The customers of the period.</summary>
    public async Task<IReadOnlyList<CreditMemoReasonRowDto>> SummaryAsync(CreditMemoReasonQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = PeriodOf(query);
        var name = string.IsNullOrWhiteSpace(query.CName) ? null : query.CName.Trim().ToUpperInvariant();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var memos = await repository.FindMemosAsync(new CreditMemoReasonFilter(from, to, name), companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return [.. CreditMemoReasonReport.Summarize(memos, baseCurrency, rounder).Select(ToDto)];
    }

    /// <summary>The Credit Memo date period of the query: the given dates, 60 days ago to today by default (SD-BR-964, SD-UC-010-T02).</summary>
    public (DateOnly From, DateOnly To) PeriodOf(CreditMemoReasonQuery query) =>
        CreditMemoReasonReport.Period(query.FromDt, query.ToDt, clock.Today());

    private static CreditMemoReasonRowDto ToDto(CreditMemoReasonCustomer c) => new(
        c.CustomerId, c.CustomerName, c.ReasonCounts[0], c.ReasonCounts[1], c.ReasonCounts[2], c.ReasonCounts[3], c.ReasonCounts[4],
        c.ReasonCounts[5], c.ReasonCounts[6], c.ReasonCounts[7], c.CmAmt);
}
