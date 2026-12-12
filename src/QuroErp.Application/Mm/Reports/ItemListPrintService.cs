using System.Globalization;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Printing;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// A search condition printed above the item stock list: a print resource key and its value. With ValueIsKey the value is a print
/// resource key too (a stock option, every use flag).
/// </summary>
public sealed record ItemListCondition(string LabelKey, string? Value, bool ValueIsKey = false);

/// <summary>
/// What the item stock list prints: the company head, the conditions (print resource key and value), the rows exactly as the screen
/// gets them, the MM qty decimals and the MM unit price decimals of the base currency.
/// </summary>
public sealed record ItemListPrint(
    PrintCompany Company, IReadOnlyList<ItemListCondition> Conditions, IReadOnlyList<ItemListRowDto> Rows, int QtyDecimals,
    int PriceDecimals);

/// <summary>Renders the item stock list (Infrastructure: HTML template → PDF, one XLSX sheet).</summary>
public interface IItemListDocument
{
    Task<byte[]> PdfAsync(ItemListPrint print, PrintPaper paper, CultureInfo culture, CancellationToken cancellationToken);

    byte[] Excel(ItemListPrint print, CultureInfo culture);
}

/// <summary>Item stock list as PDF or XLSX with the same conditions, rows and columns as the screen (reports.md, MM-BR-653).</summary>
public sealed class ItemListPrintService(
    ItemListService list,
    IInventoryStatementRepository warehouses,
    ICompanyRepository companies,
    ILocalizationRepository localization,
    IItemListDocument document,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    private const string Module = "MM";

    public async Task<PrintFile> RenderAsync(ItemListQuery query, bool pdf, CultureInfo culture, CancellationToken cancellationToken)
    {
        var rows = await list.RowsAsync(query, cancellationToken);
        var filter = list.FilterOf(query);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var company = await companies.FindAsync(forUpdate: false, companyContext.CompanyId, tx, cancellationToken);
        var logo = await companies.FindLogoAsync(companyContext.CompanyId, tx, cancellationToken);
        var place = await localization.FindCompanyAsync(companyContext.CompanyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        var settings = await localization.FindDecimalSettingsAsync(companyContext.CompanyId, tx, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(tx, cancellationToken);
        var warehouse = query.WarehouseId is { } warehouseId
            ? await warehouses.FindWarehouseCodeAsync(warehouseId, companyContext.CompanyId, tx, cancellationToken)
            : null;
        await uow.CommitAsync(cancellationToken);

        var country = place?.CountryCode ?? CountryProfiles.Us;
        var baseCurrency = place?.BaseCurrencyCode ?? "USD";
        var policy = new DecimalPolicy(
            country,
            settings.Select(s => new DecimalSetting(s.Module, s.QtyDecimals, Rounding.ParseMode(s.RoundingMode))),
            countryDecimals.Select(c => new CountryDecimal(c.CountryCode, c.Module, c.UnitPriceDecimals)),
            currencies.ToDictionary(c => c.CurrencyCode, c => c.CountryCode));
        var priceDecimals = countryDecimals.Any(c => c.Module == Module)
            ? policy.UnitPriceDecimalsOf(Module, baseCurrency)
            : currencies.FirstOrDefault(c => c.CurrencyCode == baseCurrency)?.Decimals ?? 2;

        List<ItemListCondition> conditions =
        [
            new("Print.ItemList.ItemType", filter.ItemType),
            new("Print.ItemList.ItemClass", filter.ItemClass),
            new("Print.ItemList.ItemCd", filter.ItemCdPrefix),
            filter.Valid is { } valid
                ? new("Print.ItemList.ValidFlag", valid)
                : new("Print.ItemList.ValidFlag", "Print.ItemList.ValidFlag.All", ValueIsKey: true),
            new("Print.ItemList.StockOption", "Print.ItemList.StockOption." + (query.StockOption ?? StockViewOption.All), ValueIsKey: true),
            new("Print.ItemList.Warehouse", warehouse),
            new("Print.ItemList.SalesMonth", filter.SalesFrom.ToString("yyyy-MM", CultureInfo.InvariantCulture)),
        ];
        var print = new ItemListPrint(
            new PrintCompany(company?.Name ?? string.Empty, [], company?.TelNo, company?.Email, logo?.LogoImage, logo?.LogoContentType),
            [.. conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value))], rows,
            policy.SettingOf(DecimalModule.Mm).QtyDecimals, priceDecimals);
        const string name = "item-list";
        return pdf
            ? new PrintFile(await document.PdfAsync(print, PrintPaper.ForCountry(place?.CountryCode), culture, cancellationToken), name + ".pdf",
                PurchaseOrderPrintService.PdfType)
            : new PrintFile(document.Excel(print, culture), name + ".xlsx", PurchaseOrderPrintService.XlsxType);
    }
}
