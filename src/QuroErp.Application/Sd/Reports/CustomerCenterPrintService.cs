using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// A search condition printed above the rows: a print resource key and its value. With ValueIsKey the value is a print resource
/// key too (the use flag).
/// </summary>
public sealed record CustomerCenterCondition(string LabelKey, string? Value, bool ValueIsKey = false);

/// <summary>
/// What the customer center prints: the company head, the conditions, the rows exactly as the screen gets them, and the amount
/// decimals of each currency (BC-BR-421).
/// </summary>
public sealed record CustomerCenterPrint(
    PrintCompany Company, IReadOnlyList<CustomerCenterCondition> Conditions, IReadOnlyList<CustomerCenterRowDto> Rows,
    IReadOnlyDictionary<string, int> AmountDecimals)
{
    /// <summary>The amount decimals of a currency, 2 for a currency without a setting.</summary>
    public int DecimalsOf(string currencyCode) => AmountDecimals.GetValueOrDefault(currencyCode, 2);
}

/// <summary>Renders the customer center (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface ICustomerCenterDocument
{
    Task<byte[]> PdfAsync(CustomerCenterPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(CustomerCenterPrint print, CultureInfo culture);
}

/// <summary>Customer center as PDF or XLSX with the same rows and columns as the screen (reports.md, SD-BR-812).</summary>
public sealed class CustomerCenterPrintService(
    CustomerCenterService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ICustomerCenterDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public const string FileName = "customer-center";

    public async Task<PrintFile> RenderAsync(CustomerCenterQuery query, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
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

        var filter = CustomerCenterService.FilterOf(query);
        List<CustomerCenterCondition> conditions =
        [
            new("Print.CustomerCenter.CName", filter.NamePrefix),
            new("Print.CustomerCenter.Phone", filter.Phone),
            new("Print.CustomerCenter.Address", filter.Address),
            new("Print.CustomerCenter.ValidFlag", "Print.CustomerCenter.ValidFlag." + (filter.Valid ?? "ALL"), ValueIsKey: true),
            new("Print.CustomerCenter.Rows", filter.Rows.ToString(CultureInfo.InvariantCulture)),
        ];
        var print = new CustomerCenterPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            currencies.ToDictionary(c => c.CurrencyCode, c => c.Decimals, StringComparer.Ordinal));
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken),
                FileName + ".pdf", PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), FileName + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }
}
