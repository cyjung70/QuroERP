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
public sealed record CustomerStatementCondition(string LabelKey, string? Value);

/// <summary>
/// What the customer statement report prints: the company head, the conditions, the customer list or the statements exactly as the
/// screen gets them, and the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record CustomerStatementPrint(
    PrintCompany Company, IReadOnlyList<CustomerStatementCondition> Conditions, CustomerStatementReportDto? Summary,
    CustomerStatementDetailDto? DetailReport, IReadOnlyDictionary<string, int> AmountDecimals)
{
    public bool Detail => DetailReport is not null;

    public string BaseCurrencyCode => Summary?.BaseCurrencyCode ?? DetailReport?.BaseCurrencyCode ?? "USD";

    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the customer statement report (Infrastructure: HTML template → PDF).</summary>
public interface ICustomerStatementDocument
{
    Task<byte[]> PdfAsync(CustomerStatementPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>
/// Customer statement list and statements as PDF with the same rows as the screen (reports.md, SD-BR-807); the statements print one
/// customer and currency per page.
/// </summary>
public sealed class CustomerStatementPrintService(
    CustomerStatementService report,
    ICustomerStatementRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ICustomerStatementDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(
        CustomerStatementQuery query, bool detail, CultureInfo culture, CancellationToken cancellationToken)
    {
        var summary = detail ? null : await report.SummaryAsync(query, cancellationToken);
        var detailReport = detail ? await report.DetailAsync(query, cancellationToken) : null;
        var customerIds = detail ? CustomerStatementService.CustomersOf(query) : null;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var customers = customerIds is null ? [] : await repository.FindCustomerNamesAsync(customerIds, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var from = summary?.FromDt ?? detailReport!.FromDt;
        var to = summary?.ToDt ?? detailReport!.ToDt;
        List<CustomerStatementCondition> conditions =
        [
            new("Print.CustomerStatement.FromDt", detail ? from.ToString("d", culture) : null),
            new("Print.CustomerStatement.ToDt", to.ToString("d", culture)),
            new("Print.CustomerStatement.CName", CustomerStatementService.NameOf(query)),
            new("Print.CustomerStatement.Rows", detail ? null : CustomerStatementReport.RowsOf(query.Rows).ToString(culture)),
            new("Print.CustomerStatement.CurrencyCode", CustomerStatementService.CurrencyOf(query)),
            new("Print.CustomerStatement.Customers", customers.Count == 0 ? null : string.Join(", ", customers)),
        ];
        var print = new CustomerStatementPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], summary, detailReport,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        var name = detail ? "customer-statement-detail.pdf" : "customer-statement.pdf";
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name,
            PurchaseOrderPrintService.PdfType);
    }
}
