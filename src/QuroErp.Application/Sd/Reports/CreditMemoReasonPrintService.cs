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
public sealed record CreditMemoReasonCondition(string LabelKey, string? Value);

/// <summary>
/// What the Credit Memo reason report prints: the company head, the conditions, the rows exactly as the screen gets them and the
/// base currency's amount decimals.
/// </summary>
public sealed record CreditMemoReasonPrint(
    PrintCompany Company, IReadOnlyList<CreditMemoReasonCondition> Conditions, IReadOnlyList<CreditMemoReasonRowDto> Rows, int AmountDecimals);

/// <summary>Renders the Credit Memo reason report (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface ICreditMemoReasonDocument
{
    Task<byte[]> PdfAsync(CreditMemoReasonPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(CreditMemoReasonPrint print, CultureInfo culture);
}

/// <summary>Credit Memo reason report as PDF or XLSX with the same rows as the screen (reports.md, SD-BR-969).</summary>
public sealed class CreditMemoReasonPrintService(
    CreditMemoReasonService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ICreditMemoReasonDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string FileName = "credit-memo-reason";

    public async Task<PrintFile> RenderAsync(CreditMemoReasonQuery query, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await report.SummaryAsync(query, cancellationToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var baseCurrency = place?.BaseCurrencyCode ?? "USD";
        var (from, to) = report.PeriodOf(query);
        List<CreditMemoReasonCondition> conditions =
        [
            new("Print.CreditMemoReason.Period", $"{from.ToString("d", culture)} ~ {to.ToString("d", culture)}"),
            new("Print.CreditMemoReason.CName", query.CName?.Trim().ToUpperInvariant()),
        ];
        var print = new CreditMemoReasonPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2);
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), FileName + ".pdf",
                PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), FileName + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }
}
