using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>Reads of the period sales report (SD-UC-019 and the reports merged into it). Every read is the signed-in company's.</summary>
public interface IPeriodSalesRepository
{
    /// <summary>The invoices and Credit Memos, not void, dated FromDt to ToDt, with the customer's country and state (SD-BR-951).</summary>
    Task<IReadOnlyList<PeriodSalesDocument>> FindDocumentsAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The lines of those documents with the item class (SD-BR-966).</summary>
    Task<IReadOnlyList<PeriodSalesLine>> FindLinesAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Period sales report (SD-UC-019): one year by month for a row basis, supply amounts in the base currency (SD-BR-951, SD-BR-965,
/// SD-BR-966, SD-BR-981). Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class PeriodSalesService(
    IPeriodSalesRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The rows of the row basis for the query's year.</summary>
    public async Task<IReadOnlyList<PeriodSalesRowDto>> RowsAsync(
        PeriodSalesView view, PeriodSalesQuery query, CancellationToken cancellationToken)
    {
        var grouping = GroupingOf(view);
        var (from, to) = PeriodSalesReport.Period(YearOf(query));

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var documents = await repository.FindDocumentsAsync(from, to, companyId, tx, cancellationToken);
        var lines = documents.Count > 0 && PeriodSalesReport.ByLine(grouping)
            ? await repository.FindLinesAsync(from, to, companyId, tx, cancellationToken)
            : [];
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return [.. PeriodSalesReport.Summarize(grouping, documents, lines, baseCurrency, rounder).Select(Dto)];
    }

    /// <summary>The year of the query: the given one, this year by default (SD-BR-965, SD-UC-019-T02).</summary>
    public int YearOf(PeriodSalesQuery query) => PeriodSalesReport.YearOf(query.Yyyy, clock.Today());

    public static PeriodSalesGrouping GroupingOf(PeriodSalesView view) => view switch
    {
        PeriodSalesView.Class => PeriodSalesGrouping.Class,
        PeriodSalesView.CustomerRegionClass => PeriodSalesGrouping.CustomerRegionClass,
        PeriodSalesView.RegionClass => PeriodSalesGrouping.RegionClass,
        PeriodSalesView.ClassRegion => PeriodSalesGrouping.ClassRegion,
        PeriodSalesView.Customer => PeriodSalesGrouping.Customer,
        PeriodSalesView.Region => PeriodSalesGrouping.Region,
        PeriodSalesView.Rep => PeriodSalesGrouping.Rep,
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, null),
    };

    private static PeriodSalesRowDto Dto(PeriodSalesRow r) => new(
        r.Key.CustomerId, r.Key.CustomerName, r.Key.Country, r.Key.State, r.Key.Class, r.Key.Rep, r.SalesAmt, r.CreditAmt, r.NetAmt,
        r.MonthSales, r.MonthCredit);
}
