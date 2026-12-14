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
public sealed record VendorBalanceCondition(string LabelKey, string? Value);

/// <summary>
/// What the vendor balance report prints: the company head, the conditions, the summary or the detail exactly as the screen gets
/// it, and the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record VendorBalancePrint(
    PrintCompany Company, IReadOnlyList<VendorBalanceCondition> Conditions, VendorBalanceReportDto<VendorBalanceRowDto>? Summary,
    VendorBalanceReportDto<VendorBalanceDetailRowDto>? DetailReport, IReadOnlyDictionary<string, int> AmountDecimals)
{
    public bool Detail => DetailReport is not null;

    public string BaseCurrencyCode => Summary?.BaseCurrencyCode ?? DetailReport?.BaseCurrencyCode ?? "USD";

    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the vendor balance report (Infrastructure: HTML template → PDF).</summary>
public interface IVendorBalanceDocument
{
    Task<byte[]> PdfAsync(VendorBalancePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Vendor balance report and its detail as PDF with the same rows as the screen (reports.md, MM-BR-975, MM-BR-978).</summary>
public sealed class VendorBalancePrintService(
    VendorBalanceService report,
    IVendorBalanceRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IVendorBalanceDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(VendorBalanceQuery query, bool detail, CultureInfo culture, CancellationToken cancellationToken)
    {
        var summary = detail ? null : await report.SummaryAsync(query, cancellationToken);
        var detailReport = detail ? await report.DetailAsync(query, cancellationToken) : null;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var vendors = detail && VendorBalanceService.VendorIdsOf(query) is { } ids
            ? await repository.FindVendorNamesAsync(ids, companyId, tx, cancellationToken)
            : [];
        await uow.CommitAsync(cancellationToken);

        var from = summary?.FromDt ?? detailReport!.FromDt;
        var to = summary?.ToDt ?? detailReport!.ToDt;
        List<VendorBalanceCondition> conditions =
        [
            new("Print.VendorBalance.Period", $"{from.ToString("d", culture)} – {to.ToString("d", culture)}"),
            new("Print.VendorBalance.VName", string.IsNullOrWhiteSpace(query.VName) ? null : query.VName.Trim().ToUpperInvariant()),
            new("Print.VendorBalance.CurrencyCode",
                string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant()),
            new("Print.VendorBalance.Vendors", vendors.Count == 0 ? null : string.Join(", ", vendors)),
        ];
        var print = new VendorBalancePrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], summary, detailReport,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        var name = detail ? "vendor-balance-detail.pdf" : "vendor-balance.pdf";
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name,
            PurchaseOrderPrintService.PdfType);
    }
}
