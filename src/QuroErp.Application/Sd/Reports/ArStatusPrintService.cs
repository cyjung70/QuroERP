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
public sealed record ArStatusCondition(string LabelKey, string? Value);

/// <summary>
/// What the AR status report prints: the company head, the conditions, the rows exactly as the screen gets them, and the amount
/// decimals of each currency (BC-BR-421).
/// </summary>
public sealed record ArStatusPrint(
    PrintCompany Company, IReadOnlyList<ArStatusCondition> Conditions, ArStatusReportDto Report, IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the AR status report (Infrastructure: HTML template → PDF).</summary>
public interface IArStatusDocument
{
    Task<byte[]> PdfAsync(ArStatusPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>AR status report as PDF with the same rows as the screen (reports.md, SD-BR-804).</summary>
public sealed class ArStatusPrintService(
    ArStatusService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IArStatusDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="Common.BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<PrintFile> RenderAsync(ArStatusQuery query, CultureInfo culture, CancellationToken cancellationToken)
    {
        var lines = await report.LinesAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        List<ArStatusCondition> conditions =
        [
            new("Print.ArStatus.CurDt", lines.CurDt.ToString("d", culture)),
            new("Print.ArStatus.Days", lines.Days.ToString(culture)),
            new("Print.ArStatus.CurrencyCode", string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant()),
        ];
        var print = new ArStatusPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], lines,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "ar-status.pdf", PurchaseOrderPrintService.PdfType);
    }
}
