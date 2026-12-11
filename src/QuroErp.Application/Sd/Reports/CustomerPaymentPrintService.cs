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
public sealed record CustomerPaymentCondition(string LabelKey, string? Value);

/// <summary>
/// What the customer payment list prints: the company head, the conditions, the rows exactly as the screen gets them, and the
/// amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record CustomerPaymentPrint(
    PrintCompany Company, IReadOnlyList<CustomerPaymentCondition> Conditions, CustomerPaymentReportDto Report,
    IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the customer payment list (Infrastructure: HTML template → PDF).</summary>
public interface ICustomerPaymentDocument
{
    Task<byte[]> PdfAsync(CustomerPaymentPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Customer payment list as PDF with the same rows as the screen (reports.md, SD-BR-806).</summary>
public sealed class CustomerPaymentPrintService(
    CustomerPaymentService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ICustomerPaymentDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(CustomerPaymentQuery query, CultureInfo culture, CancellationToken cancellationToken)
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

        List<CustomerPaymentCondition> conditions =
        [
            new("Print.CustomerPayment.Period", $"{lines.FromDt.ToString("d", culture)} ~ {lines.ToDt.ToString("d", culture)}"),
            new("Print.CustomerPayment.CName", CustomerPaymentReport.NamePrefixOf(query.CName)),
        ];
        var print = new CustomerPaymentPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], lines,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "customer-payment.pdf", PurchaseOrderPrintService.PdfType);
    }
}
