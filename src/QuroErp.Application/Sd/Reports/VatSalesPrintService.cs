using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>A search condition printed above the rows: a print resource key and its value.</summary>
public sealed record VatSalesCondition(string LabelKey, string? Value);

/// <summary>
/// What the KR sales VAT report prints: the company head, the conditions, the report exactly as the screen gets it and the base
/// currency's amount decimals (BC-BR-421).
/// </summary>
public sealed record VatSalesPrint(PrintCompany Company, IReadOnlyList<VatSalesCondition> Conditions, VatSalesReportDto Report, int AmountDecimals);

/// <summary>Renders the KR sales VAT report (Infrastructure: HTML template → PDF, the tax invoices as CSV).</summary>
public interface IVatSalesDocument
{
    Task<byte[]> PdfAsync(VatSalesPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    /// <summary>The tax invoices (SD-BR-984) as UTF-8 CSV with the column titles in the culture's language.</summary>
    byte[] Csv(IReadOnlyList<VatSalesTaxInvoice> taxInvoices, CultureInfo culture);
}

/// <summary>KR sales VAT report as PDF, and its tax invoices as CSV, with the same rows as the screen (reports.md, SD-BR-983, SD-BR-984).</summary>
public sealed class VatSalesPrintService(
    VatSalesService report,
    IVatSalesRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IVatSalesDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string CsvType = "text/csv; charset=utf-8";

    public async Task<PrintFile> RenderAsync(VatSalesQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.ReportAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var customer = query.CustomerId is { } customerId
            ? await repository.FindCustomerNameAsync(customerId, companyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        List<VatSalesCondition> conditions =
        [
            new("Print.VatSales.Period", $"{rows.FromDt.ToString("d", culture)} ~ {rows.ToDt.ToString("d", culture)}"),
            new("Print.VatSales.Customer", customer),
        ];
        var print = new VatSalesPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            currencies.FirstOrDefault(c => c.CurrencyCode == rows.BaseCurrencyCode)?.Decimals ?? 0);
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "vat-sales.pdf", PurchaseOrderPrintService.PdfType);
    }

    /// <summary>The tax invoices of the period as CSV (SD-BR-984).</summary>
    public async Task<PrintFile> CsvAsync(VatSalesQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var data = await report.DataAsync(query, cancellationToken);
        return new PrintFile(document.Csv(data.TaxInvoices, culture), "vat-sales-tax-invoices.csv", CsvType);
    }
}
