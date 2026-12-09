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
public sealed record PeriodSalesCondition(string LabelKey, string? Value);

/// <summary>
/// What the period sales report prints: the company head, the conditions, the row basis (printed after the conditions), the rows exactly as the screen gets them,
/// the base currency and its amount decimals (BC-BR-421).
/// </summary>
public sealed record PeriodSalesPrint(
    PrintCompany Company, IReadOnlyList<PeriodSalesCondition> Conditions, PeriodSalesView View, IReadOnlyList<PeriodSalesRowDto> Rows,
    string BaseCurrencyCode, int AmountDecimals);

/// <summary>Renders the period sales report (Infrastructure: HTML template → PDF).</summary>
public interface IPeriodSalesDocument
{
    Task<byte[]> PdfAsync(PeriodSalesPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>The period sales report of a row basis as PDF with the same rows as the screen (reports.md, SD-BR-965).</summary>
public sealed class PeriodSalesPrintService(
    PeriodSalesService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IPeriodSalesDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(
        PeriodSalesView view, PeriodSalesQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.RowsAsync(view, query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var baseCurrency = place?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        List<PeriodSalesCondition> conditions =
        [
            new("Print.PeriodSales.Yyyy", report.YearOf(query).ToString(CultureInfo.InvariantCulture)),
            new("Print.PeriodSales.Currency", baseCurrency),
        ];
        var print = new PeriodSalesPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            conditions, view, rows, baseCurrency, currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2);
        return new PrintFile(
            await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            PeriodSalesRoutes.FileNameOf(view) + PeriodSalesRoutes.PdfSuffix, PurchaseOrderPrintService.PdfType);
    }
}
