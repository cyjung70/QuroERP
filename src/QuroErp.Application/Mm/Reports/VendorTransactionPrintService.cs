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
public sealed record VendorTransactionCondition(string LabelKey, string? Value);

/// <summary>
/// What the vendor transaction report prints: the company head, the conditions, the rows exactly as the screen gets them, and
/// the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record VendorTransactionPrint(
    PrintCompany Company, IReadOnlyList<VendorTransactionCondition> Conditions, VendorTransactionReportDto Report,
    IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the vendor transaction report (Infrastructure: HTML template → PDF).</summary>
public interface IVendorTransactionDocument
{
    Task<byte[]> PdfAsync(VendorTransactionPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Vendor transaction report as PDF with the same rows as the screen (reports.md, MM-BR-976).</summary>
public sealed class VendorTransactionPrintService(
    VendorTransactionService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IVendorTransactionDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="Common.BadRequestException">Common-E-005 (vendorId) without a vendor.</exception>
    /// <exception cref="Common.NotFoundException">Common-E-006 when the company has no such vendor.</exception>
    public async Task<PrintFile> RenderAsync(VendorTransactionQuery query, CultureInfo culture, CancellationToken cancellationToken)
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

        List<VendorTransactionCondition> conditions =
        [
            new("Print.VendorTransaction.VName", rows.VName),
            new("Print.VendorTransaction.FromDt", rows.From.ToString("d", culture)),
            new("Print.VendorTransaction.ToDt", rows.To.ToString("d", culture)),
        ];
        var print = new VendorTransactionPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            conditions, rows, currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "vendor-transactions.pdf", PurchaseOrderPrintService.PdfType);
    }
}
