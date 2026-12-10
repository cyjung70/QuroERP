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
public sealed record MonthlyReportCondition(string LabelKey, string? Value);

/// <summary>
/// What the monthly report prints: the company head, the conditions, the report exactly as the screen gets it and the decimals of
/// the base currency (BC-BR-421).
/// </summary>
public sealed record MonthlyReportPrint(
    PrintCompany Company, IReadOnlyList<MonthlyReportCondition> Conditions, MonthlyReportDto Report, int AmountDecimals);

/// <summary>Renders the monthly report (Infrastructure: HTML template → PDF).</summary>
public interface IMonthlyReportDocument
{
    Task<byte[]> PdfAsync(MonthlyReportPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Monthly report as PDF with the same rows as the screen (reports.md, SD-BR-811).</summary>
public sealed class MonthlyReportPrintService(
    MonthlyReportService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IMonthlyReportDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(MonthlyReportQuery query, CultureInfo culture, CancellationToken cancellationToken)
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

        var decimals = currencies.FirstOrDefault(c => c.CurrencyCode == rows.BaseCurrencyCode)?.Decimals ?? 2;
        var print = new MonthlyReportPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [
                new("Print.MonthlyReport.CurDt", rows.CurDt.ToString("d", culture)),
                new("Print.MonthlyReport.CurrencyCode", rows.BaseCurrencyCode),
            ],
            rows, decimals);
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "monthly-report.pdf", PurchaseOrderPrintService.PdfType);
    }
}
