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
public sealed record ArAgingCondition(string LabelKey, string? Value);

/// <summary>
/// What the AR aging report prints: the company head, the conditions, the summary or the detail exactly as the screen gets it, and
/// the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record ArAgingPrint(
    PrintCompany Company, IReadOnlyList<ArAgingCondition> Conditions, ArAgingReportDto<ArAgingRowDto>? Summary,
    ArAgingReportDto<ArAgingDetailRowDto>? DetailReport, IReadOnlyDictionary<string, int> AmountDecimals)
{
    public bool Detail => DetailReport is not null;

    public int Days => Summary?.Days ?? DetailReport?.Days ?? 30;

    public string BaseCurrencyCode => Summary?.BaseCurrencyCode ?? DetailReport?.BaseCurrencyCode ?? "USD";

    public IReadOnlyList<ArAgingCurrencyTotalDto> CurrencyTotals => Summary?.CurrencyTotals ?? DetailReport?.CurrencyTotals ?? [];

    public ArAgingAmountsDto? BaseTotal => Summary?.BaseTotal ?? DetailReport?.BaseTotal;

    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the AR aging report (Infrastructure: HTML template → PDF).</summary>
public interface IArAgingDocument
{
    Task<byte[]> PdfAsync(ArAgingPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>AR aging report and its detail as PDF with the same rows as the screen (reports.md, SD-BR-803).</summary>
public sealed class ArAgingPrintService(
    ArAgingService report,
    IArAgingRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IArAgingDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="Common.BadRequestException">SD-E-802 when the bucket days are not 1 to 365.</exception>
    public async Task<PrintFile> RenderAsync(ArAgingQuery query, bool detail, CultureInfo culture, CancellationToken cancellationToken)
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
        var customer = detail && query.CustomerId is { } customerId
            ? await repository.FindCustomerNameAsync(customerId, companyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        var asOf = summary?.CurDt ?? detailReport!.CurDt;
        var days = summary?.Days ?? detailReport!.Days;
        List<ArAgingCondition> conditions =
        [
            new("Print.ArAging.CurDt", asOf.ToString("d", culture)),
            new("Print.ArAging.Days", days.ToString(culture)),
            new("Print.ArAging.CurrencyCode", string.IsNullOrWhiteSpace(query.CurrencyCode) ? null : query.CurrencyCode.Trim().ToUpperInvariant()),
            new("Print.ArAging.Customer", customer),
        ];
        var print = new ArAgingPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], summary, detailReport,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        var name = detail ? "ar-aging-detail.pdf" : "ar-aging.pdf";
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name,
            PurchaseOrderPrintService.PdfType);
    }
}
