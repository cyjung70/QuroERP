using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>A search condition printed above the rows: a print resource key and its value.</summary>
public sealed record VatPurchaseCondition(string LabelKey, string? Value);

/// <summary>
/// What the KR purchase VAT report prints: the company head, the conditions, the report exactly as the screen gets it and the base
/// currency's amount decimals (BC-BR-421).
/// </summary>
public sealed record VatPurchasePrint(
    PrintCompany Company, IReadOnlyList<VatPurchaseCondition> Conditions, VatPurchaseReportDto Report, int AmountDecimals);

/// <summary>Renders the KR purchase VAT report (Infrastructure: HTML template → PDF, the vendor rows as CSV).</summary>
public interface IVatPurchaseDocument
{
    Task<byte[]> PdfAsync(VatPurchasePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    /// <summary>The vendor tax invoice rows (MM-BR-982) as UTF-8 CSV with the column titles in the culture's language.</summary>
    byte[] Csv(VatPurchaseReportDto report, CultureInfo culture);
}

/// <summary>KR purchase VAT report as PDF, and its vendor rows as CSV, with the same rows as the screen (reports.md, MM-BR-982).</summary>
public sealed class VatPurchasePrintService(
    VatPurchaseService report,
    IVatPurchaseRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IVatPurchaseDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string CsvType = "text/csv; charset=utf-8";

    public async Task<PrintFile> RenderAsync(VatPurchaseQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.ReportAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var vendor = query.VendorId is { } vendorId ? await repository.FindVendorNameAsync(vendorId, companyId, tx, cancellationToken) : null;
        await uow.CommitAsync(cancellationToken);

        List<VatPurchaseCondition> conditions =
        [
            new("Print.VatPurchase.Period", $"{rows.FromDt.ToString("d", culture)} ~ {rows.ToDt.ToString("d", culture)}"),
            new("Print.VatPurchase.Vendor", vendor),
        ];
        var print = new VatPurchasePrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            currencies.FirstOrDefault(c => c.CurrencyCode == rows.BaseCurrencyCode)?.Decimals ?? 0);
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "vat-purchase.pdf", PurchaseOrderPrintService.PdfType);
    }

    /// <summary>The vendor tax invoice rows of the report as CSV (MM-BR-982).</summary>
    public async Task<PrintFile> CsvAsync(VatPurchaseQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.ReportAsync(query, cancellationToken);
        return new PrintFile(document.Csv(rows, culture), "vat-purchase.csv", CsvType);
    }
}
