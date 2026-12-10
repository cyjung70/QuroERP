using System.Data;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Application.Sd.Reports;

/// <summary>
/// The sales lines of a sales analysis view: document date from From to To, and only the conditions the view uses. CNamePrefix
/// and ItemCdPrefix are upper case. CustomerIds limits to those customers; Valid is the item's use flag Y or N, or null for every
/// item; ItemType is set only when the user picked one (SD-BR-951).
/// </summary>
public sealed record SalesLineFilter(
    DateOnly From, DateOnly To, string? CNamePrefix = null, IReadOnlyList<long>? CustomerIds = null, string? ItemType = null,
    string? ItemClass = null, string? Valid = null, string? ItemCdPrefix = null, long? ItemId = null);

/// <summary>Reads of the sales analysis (SD-UC-011 to SD-UC-018, SD-UC-022). Every read is the signed-in company's.</summary>
public interface ISalesAnalysisRepository
{
    /// <summary>The invoice and Credit Memo lines, not void, of the filter (SD-BR-951).</summary>
    Task<IReadOnlyList<SalesLine>> FindLinesAsync(SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The sales order lines whose order date is in the period, with the filter's item conditions (SD-BR-956).</summary>
    Task<IReadOnlyList<SalesOrderClassLine>> FindOrderLinesAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The items of the filter's item conditions with their current stock (SD-BR-957).</summary>
    Task<IReadOnlyList<SalesItem>> FindItemsAsync(SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The names of the company's customers among the ids, for the printed conditions.</summary>
    Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The code of the company's item, or null.</summary>
    Task<string?> FindItemCodeAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Sales analysis (screen "Sales Analysis", SD-UC-011): sales by customer, item, item 2, item × customer, sales rep and item class,
/// each with its detail where the legacy report had one (SD-BR-951 to SD-BR-959, SD-BR-965, SD-BR-966). Amounts are supply amounts
/// in the base currency (SD-BR-981). Read only. The screen, PDF and Excel use these rows.
/// </summary>
public sealed class SalesAnalysisService(
    ISalesAnalysisRepository repository,
    ILocalizationRepository localization,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext,
    IBusinessClock clock)
{
    /// <summary>A required condition is missing (400).</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>SD-BR-952.</summary>
    public async Task<IReadOnlyList<SalesByCustomerRowDto>> CustomerAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.Customer, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.ByCustomer(data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByCustomerRowDto(r.CustomerId, r.CustomerName, r.Type, r.Amount, r.Rep))];
    }

    /// <summary>SD-BR-953.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (customerIds) without a customer.</exception>
    public async Task<IReadOnlyList<SalesByCustomerDetailRowDto>> CustomerDetailAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.CustomerDetail, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.CustomerDetail(data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByCustomerDetailRowDto(r.SalesInvoiceId, r.CustomerId, r.CustomerName, r.DnDt, r.DnNo, r.Type, r.Amount, r.RunningAmt))];
    }

    /// <summary>SD-BR-956.</summary>
    public async Task<IReadOnlyList<SalesByItemRowDto>> ItemAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.Item, query), orders: true, items: false, cancellationToken);
        return [.. SalesAnalysisReport.ByItemClass(data.Orders, data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByItemRowDto(r.ItemClass, r.SoQty, r.SoAmt, r.SalesQty, r.SalesAmt, r.DiffQty, r.DiffAmt))];
    }

    /// <summary>SD-BR-957.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (itemClass) without an item class.</exception>
    public async Task<IReadOnlyList<SalesByItem2RowDto>> Item2Async(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.Item2, query), orders: false, items: true, cancellationToken);
        return [.. SalesAnalysisReport.ByItem(data.Items, data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByItem2RowDto(r.ItemId, r.ItemClass, r.Inactive, r.ItemCd, r.ItemName, r.OnhandQty, r.SalesQty, r.SalesAmt))];
    }

    /// <summary>SD-BR-958.</summary>
    public async Task<IReadOnlyList<SalesByItemCustomerRowDto>> ItemCustomerAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.ItemCustomer, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.ItemCustomer(data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByItemCustomerRowDto(
                r.SalesInvoiceLineId, r.ItemClass, r.ItemCd, r.ItemName, r.Qty, r.Amount, r.CustomerName, r.DnDt, r.DnNo))];
    }

    /// <summary>SD-BR-959.</summary>
    /// <exception cref="BadRequestException">Common-E-005 (itemId) without an item.</exception>
    public async Task<IReadOnlyList<SalesByItemDetailRowDto>> ItemDetailAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.ItemDetail, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.ItemDetail(data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByItemDetailRowDto(
                r.SalesInvoiceLineId, r.ItemClass, r.ItemCd, r.DnDt, r.DnNo, r.CustomerName, r.Qty, r.Price, r.CurrencyCode, r.Amount))];
    }

    /// <summary>SD-BR-954.</summary>
    public async Task<IReadOnlyList<SalesByRepRowDto>> RepAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.Rep, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.ByRep(data.Lines, data.BaseCurrency, data.Rounder).Select(r => new SalesByRepRowDto(r.Rep, r.Amount))];
    }

    /// <summary>SD-BR-955.</summary>
    public async Task<IReadOnlyList<SalesByRepDetailRowDto>> RepDetailAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.RepDetail, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.RepDetail(data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByRepDetailRowDto(r.Rep, r.CustomerName, r.SalesInvoiceId, r.DnNo, r.DnDt, r.Amount, r.Subtotal))];
    }

    /// <summary>SD-BR-965, SD-BR-966.</summary>
    public async Task<IReadOnlyList<SalesByClassRowDto>> ClassAsync(SalesAnalysisQuery query, CancellationToken cancellationToken)
    {
        var data = await ReadAsync(FilterOf(SalesAnalysisView.Class, query), orders: false, items: false, cancellationToken);
        return [.. SalesAnalysisReport.ByClassYear(data.Lines, data.BaseCurrency, data.Rounder)
            .Select(r => new SalesByClassRowDto(r.ItemClass, r.TotalSales, r.TotalCredit, r.TotalActual, r.Sales, r.Credit))];
    }

    /// <summary>
    /// The document date period of a view: the given dates or the view's default ending today in the company time zone; the item
    /// class view's year (SD-UC-011-T02).
    /// </summary>
    public (DateOnly From, DateOnly To) PeriodOf(SalesAnalysisView view, SalesAnalysisQuery query) =>
        SalesAnalysisReport.Period(view, query.FromDt, query.ToDt, query.Year, clock.Today());

    /// <summary>The conditions a view reads, checked: the customer detail needs a customer, item 2 an item class, the item detail an item.</summary>
    public SalesLineFilter FilterOf(SalesAnalysisView view, SalesAnalysisQuery query)
    {
        var (from, to) = PeriodOf(view, query);
        var itemClass = Clean(query.ItemClass);
        var valid = Clean(query.ValidFlag)?.ToUpperInvariant() is "Y" or "N" ? query.ValidFlag!.Trim().ToUpperInvariant() : null;
        switch (view)
        {
            case SalesAnalysisView.Customer:
                return new SalesLineFilter(from, to, CNamePrefix: Clean(query.CName)?.ToUpperInvariant());
            case SalesAnalysisView.CustomerDetail:
                var customers = query.CustomerIds?.Distinct().ToList() ?? [];
                if (customers.Count == 0)
                {
                    throw new BadRequestException(RequiredCode, "customerIds");
                }
                return new SalesLineFilter(from, to, CustomerIds: customers);
            case SalesAnalysisView.Item or SalesAnalysisView.ItemCustomer:
                return new SalesLineFilter(from, to, ItemType: Clean(query.ItemType), ItemClass: itemClass, Valid: valid);
            case SalesAnalysisView.Item2:
                if (itemClass is null)
                {
                    throw new BadRequestException(RequiredCode, "itemClass");
                }
                return new SalesLineFilter(
                    from, to, ItemType: Clean(query.ItemType), ItemClass: itemClass, Valid: valid, ItemCdPrefix: Clean(query.ItemCd)?.ToUpperInvariant());
            case SalesAnalysisView.ItemDetail:
                if (query.ItemId is not { } itemId)
                {
                    throw new BadRequestException(RequiredCode, "itemId");
                }
                return new SalesLineFilter(from, to, ItemId: itemId);
            default:
                return new SalesLineFilter(from, to);
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<SalesData> ReadAsync(SalesLineFilter filter, bool orders, bool items, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var companyId = companyContext.CompanyId;
        var lines = await repository.FindLinesAsync(filter, companyId, tx, cancellationToken);
        var orderLines = orders ? await repository.FindOrderLinesAsync(filter, companyId, tx, cancellationToken) : [];
        var itemList = items ? await repository.FindItemsAsync(filter, companyId, tx, cancellationToken) : [];
        var company = await localization.FindCompanyAsync(companyId, tx, cancellationToken);
        var currencies = await localization.FindCurrenciesAsync(tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        // The company's base currency (USD without a company) and the currency decimals (BC-BR-421)
        var baseCurrency = company?.BaseCurrencyCode ?? CountryProfiles.Get(CountryProfiles.Us).BaseCurrencyCode;
        var rounder = new AmountRounder(currencies.Select(c => new Currency(c.CurrencyCode, c.Decimals)));
        return new SalesData(lines, orderLines, itemList, baseCurrency, rounder);
    }

    private sealed record SalesData(
        IReadOnlyList<SalesLine> Lines, IReadOnlyList<SalesOrderClassLine> Orders, IReadOnlyList<SalesItem> Items, string BaseCurrency,
        IAmountRounder Rounder);
}
