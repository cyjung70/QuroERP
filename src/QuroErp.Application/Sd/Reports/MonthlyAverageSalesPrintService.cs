using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Sd.Reports;

/// <summary>A search condition printed above the rows: a print resource key and its value.</summary>
public sealed record MonthlyAverageSalesCondition(string LabelKey, string? Value);

/// <summary>
/// What the monthly average sales report prints: the company head, summary or detail, the conditions, the rows exactly as the screen
/// gets them, the SD qty decimals and the base currency's amount decimals.
/// </summary>
public sealed record MonthlyAverageSalesPrint(
    PrintCompany Company, bool Detail, IReadOnlyList<MonthlyAverageSalesCondition> Conditions, IReadOnlyList<MonthlyAverageSalesRowDto> Rows,
    int QtyDecimals, int AmountDecimals);

/// <summary>Renders the monthly average sales report (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface IMonthlyAverageSalesDocument
{
    Task<byte[]> PdfAsync(MonthlyAverageSalesPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(MonthlyAverageSalesPrint print, CultureInfo culture);
}

/// <summary>Monthly average sales report and its detail as PDF or XLSX with the same rows as the screen (reports.md, SD-BR-969).</summary>
public sealed class MonthlyAverageSalesPrintService(
    MonthlyAverageSalesService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IMonthlyAverageSalesDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="QuroErp.Application.Common.BadRequestException">
    /// The checks of <see cref="MonthlyAverageSalesService.DetailAsync"/>.
    /// </exception>
    public async Task<PrintFile> RenderAsync(
        MonthlyAverageSalesQuery query, bool detail, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = detail ? await report.DetailAsync(query, cancellationToken) : await report.SummaryAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var baseCurrency = place?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        List<MonthlyAverageSalesCondition> conditions =
        [
            new("Print.MonthlyAverageSales.CurDt", report.ReportDateOf(query).ToString("d", culture)),
            new("Print.MonthlyAverageSales.ItemClass", detail ? query.ItemClass?.Trim() : null),
        ];
        var print = new MonthlyAverageSalesPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            detail, [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            MonthlyAverageSalesService.QtyDecimals(place?.CountryCode ?? CountryProfiles.Us, settings),
            currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2);
        var name = detail ? "monthly-average-sales-detail" : "monthly-average-sales";
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name + ".pdf",
                PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), name + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }
}
