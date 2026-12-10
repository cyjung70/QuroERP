using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.Reports;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// A search condition printed above the rows: a print resource key and its value. With ValueIsKey the value is a print resource
/// key too (the use flag).
/// </summary>
public sealed record VendorCenterCondition(string LabelKey, string? Value, bool ValueIsKey = false);

/// <summary>
/// What the vendor center prints: the company head, the conditions, the rows exactly as the screen gets them, and the amount
/// decimals of each currency (BC-BR-421).
/// </summary>
public sealed record VendorCenterPrint(
    PrintCompany Company, IReadOnlyList<VendorCenterCondition> Conditions, IReadOnlyList<VendorCenterRowDto> Rows,
    IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the vendor center (Infrastructure: HTML template → PDF).</summary>
public interface IVendorCenterDocument
{
    Task<byte[]> PdfAsync(VendorCenterPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Vendor center as PDF with the same rows as the screen (reports.md, MM-BR-977).</summary>
public sealed class VendorCenterPrintService(
    VendorCenterService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IVendorCenterDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string FileName = "vendor-center.pdf";

    public async Task<PrintFile> RenderAsync(VendorCenterQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.RowsAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var filter = VendorCenterService.FilterOf(query);
        List<VendorCenterCondition> conditions =
        [
            new("Print.VendorCenter.VName", filter.NamePrefix),
            new("Print.VendorCenter.ValidFlag", "Print.VendorCenter.ValidFlag." + (filter.Valid ?? "ALL"), ValueIsKey: true),
        ];
        var print = new VendorCenterPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), FileName,
            PurchaseOrderPrintService.PdfType);
    }
}
