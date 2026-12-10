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
public sealed record SalesTaxCondition(string LabelKey, string? Value);

/// <summary>
/// What the US Sales Tax report prints: the company head, the conditions, the report exactly as the screen gets it and the base
/// currency's amount decimals (BC-BR-421).
/// </summary>
public sealed record SalesTaxPrint(PrintCompany Company, IReadOnlyList<SalesTaxCondition> Conditions, SalesTaxReportDto Report, int AmountDecimals);

/// <summary>Renders the US Sales Tax report (Infrastructure: HTML template → PDF).</summary>
public interface ISalesTaxDocument
{
    Task<byte[]> PdfAsync(SalesTaxPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>US Sales Tax report as PDF with the same rows as the screen (reports.md, SD-BR-982).</summary>
public sealed class SalesTaxPrintService(
    SalesTaxService report,
    ISalesTaxRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ISalesTaxDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string FileName = "sales-tax.pdf";

    public async Task<PrintFile> RenderAsync(SalesTaxQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.ReportAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var area = query.TaxAreaId is { } areaId ? await repository.FindTaxAreaNameAsync(areaId, companyId, tx, cancellationToken) : null;
        await uow.CommitAsync(cancellationToken);

        List<SalesTaxCondition> conditions =
        [
            new("Print.SalesTax.Period", $"{rows.FromDt.ToString("d", culture)} ~ {rows.ToDt.ToString("d", culture)}"),
            new("Print.SalesTax.StateCode", query.StateCode?.Trim().ToUpperInvariant()),
            new("Print.SalesTax.TaxArea", area),
        ];
        var print = new SalesTaxPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            currencies.FirstOrDefault(c => c.CurrencyCode == rows.BaseCurrencyCode)?.Decimals ?? 2);
        return new PrintFile(
            await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), FileName,
            PurchaseOrderPrintService.PdfType);
    }
}
