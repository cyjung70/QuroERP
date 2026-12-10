using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>Reads of the monthly average sales report (SD-UC-023, SD-UC-024). Every read is the signed-in company's.</summary>
public interface IMonthlyAverageSalesRepository
{
    /// <summary>
    /// The item lines of invoices and Credit Memos, not void, dated from <paramref name="fromDt"/> to <paramref name="toDt"/>
    /// (SD-BR-951); only items of <paramref name="itemClass"/> when it is set.
    /// </summary>
    Task<IReadOnlyList<MonthlyAverageSalesLine>> FindLinesAsync(
        DateOnly fromDt, DateOnly toDt, string? itemClass, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The date of the company's first invoice, not void, on or before <paramref name="toDt"/>; null without one.</summary>
    Task<DateOnly?> FindFirstInvoiceDateAsync(DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Monthly average sales report (SD-UC-023) and its detail (SD-UC-024): per item class, or per item of one item class, this year's,
/// the monthly average and the last 14 to 365 days' qty and supply amounts in the base currency (SD-BR-967, SD-BR-968, SD-BR-981).
/// Read only. The screen, PDF and Excel use these rows.
/// </summary>
public sealed class MonthlyAverageSalesService(
    IMonthlyAverageSalesRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>The summary rows, one per item class.</summary>
    public Task<IReadOnlyList<MonthlyAverageSalesRowDto>> SummaryAsync(MonthlyAverageSalesQuery query, CancellationToken cancellationToken) =>
        LoadAsync(query, detail: false, cancellationToken);

    /// <summary>The detail rows, one per item of the item class.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (itemClass) when no item class is given (SD-BR-968).</exception>
    public Task<IReadOnlyList<MonthlyAverageSalesRowDto>> DetailAsync(MonthlyAverageSalesQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.ItemClass))
        {
            throw new BadRequestException(MonthlyAverageSalesReport.RequiredCode, "itemClass");
        }
        return LoadAsync(query, detail: true, cancellationToken);
    }

    /// <summary>The report date of the query: the given date, or today in the company time zone (SD-BR-967, SD-UC-023-T02).</summary>
    public DateOnly ReportDateOf(MonthlyAverageSalesQuery query) => query.CurDt ?? clock.Today();

    private async Task<IReadOnlyList<MonthlyAverageSalesRowDto>> LoadAsync(
        MonthlyAverageSalesQuery query, bool detail, CancellationToken cancellationToken)
    {
        var reportDt = ReportDateOf(query);
        var (from, to) = MonthlyAverageSalesReport.Period(reportDt);
        var itemClass = detail ? query.ItemClass!.Trim() : null;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var lines = await repository.FindLinesAsync(from, to, itemClass, companyId, tx, cancellationToken);
        var firstInvoiceDt = await repository.FindFirstInvoiceDateAsync(to, companyId, tx, cancellationToken);
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company), the currency decimals (BC-BR-421) and the SD qty decimals (BC-BR-423)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        var qtyDecimals = QtyDecimals(company?.CountryCode ?? CountryProfiles.Us, settings);

        return
        [
            .. MonthlyAverageSalesReport.Build(lines, reportDt, firstInvoiceDt, detail, baseCurrency, rounder, qtyDecimals)
                .Select(r => new MonthlyAverageSalesRowDto(
                    r.ItemClass, r.ItemId, r.ItemCd, r.ItemName, r.ThisYearQty, r.ThisYearAmt, r.AvgQty, r.AvgAmt, r.Qty14, r.Amt14,
                    r.Qty30, r.Amt30, r.Qty60, r.Amt60, r.Qty90, r.Amt90, r.Qty365, r.Amt365)),
        ];
    }

    /// <summary>The SD qty decimals of the company; the default 2 for a company without its own setting.</summary>
    internal static int QtyDecimals(string countryCode, IEnumerable<DecimalSettingRow> settings)
    {
        try
        {
            return new DecimalPolicy(
                    countryCode,
                    settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))), [],
                    new Dictionary<string, string?>())
                .SettingOf(DecimalModule.Sd).QtyDecimals;
        }
        catch (Domain.Common.DomainException)
        {
            return 2;
        }
    }
}
