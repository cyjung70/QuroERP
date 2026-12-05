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
public sealed record OpenSalesOrderCondition(string LabelKey, string? Value);

/// <summary>
/// What the open sales order report prints: the company head, the conditions, the summary or the detail rows exactly as the screen
/// gets them, the SD qty decimals, the unit price decimals of each order currency and the base currency's amount decimals.
/// </summary>
public sealed record OpenSalesOrderPrint(
    PrintCompany Company, IReadOnlyList<OpenSalesOrderCondition> Conditions, IReadOnlyList<OpenSalesOrderRowDto>? Rows,
    IReadOnlyList<OpenSalesOrderDetailRowDto>? DetailRows, int QtyDecimals, IReadOnlyDictionary<string, int> PriceDecimals,
    int AmountDecimals)
{
    public bool Detail => DetailRows is not null;

    /// <summary>The unit price decimals of an order currency (BC-BR-422), the amount decimals for a currency without a setting.</summary>
    public int PriceDecimalsOf(string currencyCode) => PriceDecimals.GetValueOrDefault(currencyCode, AmountDecimals);
}

/// <summary>Renders the open sales order report (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface IOpenSalesOrderDocument
{
    Task<byte[]> PdfAsync(OpenSalesOrderPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(OpenSalesOrderPrint print, CultureInfo culture);
}

/// <summary>Open sales order report and its detail as PDF or XLSX with the same rows as the screen (reports.md, SD-BR-969).</summary>
public sealed class OpenSalesOrderPrintService(
    OpenSalesOrderService report,
    IOpenSalesOrderRepository repository,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IOpenSalesOrderDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(
        OpenSalesOrderQuery query, bool detail, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = detail ? null : await report.SummaryAsync(query, cancellationToken);
        var detailRows = detail ? await report.DetailAsync(query, cancellationToken) : null;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var company = await companies.FindAsync(forUpdate: false, companyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyId, tx, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(tx, cancellationToken);
        var customer = detail && query.CustomerId is { } customerId
            ? await repository.FindCustomerNameAsync(customerId, companyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        var country = place?.CountryCode ?? CountryProfiles.Us;
        var policy = new DecimalPolicy(
            country,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(c => new CountryDecimal(c.CountryCode, c.Module, c.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode, StringComparer.Ordinal));
        var baseCurrency = place?.BaseCurrencyCode ?? "USD";
        var priceDecimals = (detailRows ?? []).Select(r => r.CurrencyCode).Distinct(StringComparer.Ordinal)
            .ToDictionary(c => c, c => PriceDecimals(policy, c), StringComparer.Ordinal);

        var (from, to) = report.PeriodOf(query);
        List<OpenSalesOrderCondition> conditions =
        [
            new("Print.OpenSalesOrder.Period", $"{from.ToString("d", culture)} ~ {to.ToString("d", culture)}"),
            new("Print.OpenSalesOrder.CName", query.CName?.Trim().ToUpperInvariant()),
            new("Print.OpenSalesOrder.Customer", customer),
        ];
        var print = new OpenSalesOrderPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows, detailRows,
            Qty(policy), priceDecimals, currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2);
        var name = detail ? "open-sales-order-detail" : "open-sales-order";
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name + ".pdf",
                PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), name + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }

    // A company without its own setting prints the default qty decimals
    private static int Qty(DecimalPolicy policy)
    {
        try
        {
            return policy.SettingOf(DecimalModule.Sd).QtyDecimals;
        }
        catch (Domain.Common.DomainException)
        {
            return 2;
        }
    }

    private static int PriceDecimals(DecimalPolicy policy, string currencyCode)
    {
        try
        {
            return policy.UnitPriceDecimalsOf(DecimalModule.Sd, currencyCode);
        }
        catch (Domain.Common.DomainException)
        {
            return 2;
        }
    }
}
