using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>A search condition printed above the rows: a print resource key and its value.</summary>
public sealed record DailyReportCondition(string LabelKey, string? Value);

/// <summary>
/// What the daily report prints: the company head, the conditions, the report as the screen gets it (the PDF shows its sales per
/// customer and its receipts, SD-BR-810) and the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record DailyReportPrint(
    PrintCompany Company, IReadOnlyList<DailyReportCondition> Conditions, DailyReportDto Report, IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the daily report (Infrastructure: HTML template → PDF).</summary>
public interface IDailyReportDocument
{
    Task<byte[]> PdfAsync(DailyReportPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Daily report as PDF: the day's sales per customer and its receipts (reports.md, SD-BR-810).</summary>
public sealed class DailyReportPrintService(
    DailyReportService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IDailyReportDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(DailyReportQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.ReportAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var print = new DailyReportPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [new("Print.DailyReport.CurDt", rows.CurDt.ToString("d", culture))], rows,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "daily-report.pdf", PurchaseOrderPrintService.PdfType);
    }
}
