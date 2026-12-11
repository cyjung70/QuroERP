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
public sealed record ApAgingCondition(string LabelKey, string? Value);

/// <summary>
/// What the AP aging report prints: the company head, the conditions, the rows exactly as the screen gets them, and the amount
/// decimals of each currency (BC-BR-421).
/// </summary>
public sealed record ApAgingPrint(
    PrintCompany Company, IReadOnlyList<ApAgingCondition> Conditions, ApAgingReportDto Report, IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the AP aging report (Infrastructure: HTML template → PDF).</summary>
public interface IApAgingDocument
{
    Task<byte[]> PdfAsync(ApAgingPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>AP aging report as PDF with the same rows as the screen (reports.md, MM-BR-973).</summary>
public sealed class ApAgingPrintService(
    ApAgingService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IApAgingDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="Common.BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<PrintFile> RenderAsync(ApAgingQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var summary = await report.SummaryAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        List<ApAgingCondition> conditions =
        [
            new("Print.ApAging.CurDt", summary.CurDt.ToString("d", culture)),
            new("Print.ApAging.Days", summary.Days.ToString(culture)),
        ];
        var print = new ApAgingPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            conditions, summary, currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "ap-aging.pdf", PurchaseOrderPrintService.PdfType);
    }
}
