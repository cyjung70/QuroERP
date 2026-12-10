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
public sealed record CustomerTransactionCondition(string LabelKey, string? Value);

/// <summary>
/// What the customer transaction report prints: the company head, the conditions, the rows exactly as the screen gets them, and
/// the amount decimals of each currency (BC-BR-421).
/// </summary>
public sealed record CustomerTransactionPrint(
    PrintCompany Company, IReadOnlyList<CustomerTransactionCondition> Conditions, CustomerTransactionReportDto Report,
    IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the customer transaction report (Infrastructure: HTML template → PDF).</summary>
public interface ICustomerTransactionDocument
{
    Task<byte[]> PdfAsync(CustomerTransactionPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);
}

/// <summary>Customer transaction report as PDF with the same rows as the screen (reports.md, SD-BR-808).</summary>
public sealed class CustomerTransactionPrintService(
    CustomerTransactionService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ICustomerTransactionDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <exception cref="Common.BadRequestException">Common-E-005 (customerId) without a customer.</exception>
    /// <exception cref="Common.NotFoundException">Common-E-006 when the company has no such customer.</exception>
    public async Task<PrintFile> RenderAsync(CustomerTransactionQuery query, CultureInfo culture, CancellationToken cancellationToken)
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

        List<CustomerTransactionCondition> conditions =
        [
            new("Print.CustomerTransaction.CName", rows.CName),
            new("Print.CustomerTransaction.FromDt", rows.From.ToString("d", culture)),
            new("Print.CustomerTransaction.ToDt", rows.To.ToString("d", culture)),
        ];
        var print = new CustomerTransactionPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            conditions, rows, currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
            "customer-transactions.pdf", PurchaseOrderPrintService.PdfType);
    }
}
