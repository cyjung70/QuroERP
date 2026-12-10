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
public sealed record CustomerBalanceCondition(string LabelKey, string? Value);

/// <summary>
/// What the customer balance report prints: the company head, the conditions, the summary or the detail exactly as the screen gets
/// it, and the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record CustomerBalancePrint(
    PrintCompany Company, IReadOnlyList<CustomerBalanceCondition> Conditions, CustomerBalanceReportDto<CustomerBalanceRowDto>? Summary,
    CustomerBalanceReportDto<CustomerBalanceDetailRowDto>? DetailReport, IReadOnlyDictionary<string, int> AmountDecimals)
{
    public bool Detail => DetailReport is not null;

    public string BaseCurrencyCode => Summary?.BaseCurrencyCode ?? DetailReport?.BaseCurrencyCode ?? "USD";

    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the customer balance report (Infrastructure: HTML template → PDF).</summary>
public interface ICustomerBalanceDocument
{
    Task<byte[]> PdfAsync(CustomerBalancePrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Customer balance report and its detail as PDF with the same rows as the screen (reports.md, SD-BR-805).</summary>
public sealed class CustomerBalancePrintService(
    CustomerBalanceService report,
    ICustomerBalanceRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ICustomerBalanceDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(CustomerBalanceQuery query, bool detail, CultureInfo culture, CancellationToken cancellationToken)
    {
        var summary = detail ? null : await report.SummaryAsync(query, cancellationToken);
        var detailReport = detail ? await report.DetailAsync(query, cancellationToken) : null;
        var customerIds = detail ? CustomerBalanceService.CustomersOf(query) : null;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var customers = customerIds is null ? [] : await repository.FindCustomerNamesAsync(customerIds, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var asOf = summary?.ToDt ?? detailReport!.ToDt;
        List<CustomerBalanceCondition> conditions =
        [
            new("Print.CustomerBalance.ToDt", asOf.ToString("d", culture)),
            new("Print.CustomerBalance.CName", CustomerBalanceService.NameOf(query)),
            new("Print.CustomerBalance.Rows", detail ? null : CustomerBalanceReport.RowsOf(query.Rows).ToString(culture)),
            new("Print.CustomerBalance.CurrencyCode", CustomerBalanceService.CurrencyOf(query)),
            new("Print.CustomerBalance.Customers", customers.Count == 0 ? null : string.Join(", ", customers)),
        ];
        var print = new CustomerBalancePrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], summary, detailReport,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        var name = detail ? "customer-balance-detail.pdf" : "customer-balance.pdf";
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name,
            PurchaseOrderPrintService.PdfType);
    }
}
