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
public sealed record LostSalesOrderCondition(string LabelKey, string? Value);

/// <summary>
/// What the lost sales order report prints: the company head, the conditions, the summary or the detail rows exactly as the screen
/// gets them, the SD qty decimals, the unit price decimals of each order currency and the base currency's amount decimals.
/// </summary>
public sealed record LostSalesOrderPrint(
    PrintCompany Company, IReadOnlyList<LostSalesOrderCondition> Conditions, IReadOnlyList<LostSalesOrderRowDto>? Rows,
    IReadOnlyList<LostSalesOrderDetailRowDto>? DetailRows, int QtyDecimals, IReadOnlyDictionary<string, int> PriceDecimals,
    int AmountDecimals)
{
    public bool Detail => DetailRows is not null;

    /// <summary>The unit price decimals of an order currency (BC-BR-422), the amount decimals for a currency without a setting.</summary>
    public int PriceDecimalsOf(string currencyCode) => PriceDecimals.GetValueOrDefault(currencyCode, AmountDecimals);
}

/// <summary>Renders the lost sales order report (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface ILostSalesOrderDocument
{
    Task<byte[]> PdfAsync(LostSalesOrderPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(LostSalesOrderPrint print, CultureInfo culture);
}

/// <summary>Lost sales order report and its detail as PDF or XLSX with the same rows as the screen (reports.md, SD-BR-969).</summary>
public sealed class LostSalesOrderPrintService(
    LostSalesOrderService report,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    ILostSalesOrderDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    public async Task<PrintFile> RenderAsync(
        LostSalesOrderQuery query, bool detail, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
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
        List<LostSalesOrderCondition> conditions =
        [
            new("Print.LostSalesOrder.Period", $"{from.ToString("d", culture)} ~ {to.ToString("d", culture)}"),
            new("Print.LostSalesOrder.ItemType", query.ItemType?.Trim()),
            new("Print.LostSalesOrder.ItemClass", query.ItemClass?.Trim()),
            new("Print.LostSalesOrder.ValidFlag", LostSalesOrderService.ValidOf(query.ValidFlag)),
            new("Print.LostSalesOrder.ItemCd", detail ? query.ItemCd?.Trim().ToUpperInvariant() : null),
        ];
        var print = new LostSalesOrderPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows, detailRows,
            Qty(policy), priceDecimals, currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2);
        var name = detail ? "lost-sales-order-detail" : "lost-sales-order";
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
