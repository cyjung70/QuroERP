using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Reports;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>Reads of the monthly report (SD-UC-043). Every read is the signed-in company's.</summary>
public interface IMonthlyReportRepository
{
    /// <summary>
    /// The flow amounts dated from <paramref name="fromDt"/> to <paramref name="toDt"/> (SD-BR-811): invoices and Credit Memos (not void)
    /// by document date, Credit Memo amounts applied to invoices by line date, goods receipts of items, payments and receipts.
    /// </summary>
    Task<IReadOnlyList<MonthlyFlow>> FindFlowsAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The sum of the monthly inventory amounts of each month (yyyyMM) from fromYearMonth to toYearMonth.</summary>
    Task<IReadOnlyList<MonthlyInventory>> FindInventoryAsync(
        string fromYearMonth, string toYearMonth, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Monthly report (SD-UC-043): a management summary across SD and MM of an as-of date, this year, the month before last, last month
/// and this month (SD-BR-811). The AR balance uses the AR aging reads (SD-BR-801), the AP balance the AP status reads (MM-BR-971).
/// Read only. The screen and the PDF use these rows.
/// </summary>
public sealed class MonthlyReportService(
    IMonthlyReportRepository repository,
    IArAgingRepository ar,
    IApStatusRepository ap,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    public async Task<MonthlyReportDto> ReportAsync(MonthlyReportQuery query, CancellationToken cancellationToken)
    {
        var periods = new MonthlyPeriods(AsOfOf(query));

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var flows = await repository.FindFlowsAsync(periods.From, periods.AsOf, companyId, tx, cancellationToken);
        var inventory = await repository.FindInventoryAsync(
            MonthlyPeriods.YearMonthOf(periods.From), MonthlyPeriods.YearMonthOf(periods.AsOf), companyId, tx, cancellationToken);
        var arFilter = new ArAgingFilter(periods.AsOf, null, null);
        var arDocuments = await ar.FindDocumentsAsync(arFilter, companyId, tx, cancellationToken);
        var arClearings = arDocuments.Count == 0 ? [] : await ar.FindClearingsAsync(arFilter, companyId, tx, cancellationToken);
        var apDocuments = await ap.FindDocumentsAsync(periods.AsOf, companyId, tx, cancellationToken);
        var apClearings = apDocuments.Count == 0 ? [] : await ap.FindClearingsAsync(periods.AsOf, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var rows = MonthlyReport.Build(periods, flows, arDocuments, arClearings, apDocuments, apClearings, inventory, baseCurrency, rounder);
        return new(periods.AsOf, baseCurrency, periods.YearFrom, periods.M2From, periods.M2To, periods.PrevFrom, periods.PrevTo,
            periods.ThisFrom,
            [.. rows.Select(r => new MonthlyReportRowDto(
                r.Item.ToString(), r.Values.ThisYear, r.Values.M2Month, r.Values.PrevMonth, r.Values.ThisMonth))]);
    }

    /// <summary>The as-of date of the query, today in the company time zone without it (SD-BR-811).</summary>
    public DateOnly AsOfOf(MonthlyReportQuery query) => query.CurDt ?? clock.Today();
}
