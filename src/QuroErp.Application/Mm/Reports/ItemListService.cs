using System.Data;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using DomainStockViewOption = QuroErp.Domain.Mm.Inventory.StockViewOption;
using StockViewOption = QuroErp.Contracts.Mm.Reports.StockViewOption;

namespace QuroErp.Application.Mm.Reports;

/// <summary>
/// Item conditions of the item stock list (MM-BR-651). ItemCdPrefix is the start of the item code in upper case. Valid is the use
/// flag Y or N, or null for every item. Stock is the on-hand range. WarehouseId limits on hand and sales qty to one warehouse.
/// SalesFrom to SalesTo is the month whose invoice qty is shown (MM-BR-652).
/// </summary>
public sealed record ItemListFilter(
    string ItemType, string? ItemClass, string? ItemCdPrefix, string? Valid, StockRange Stock, long? WarehouseId, int Rows,
    DateOnly SalesFrom, DateOnly SalesTo);

/// <summary>Reads of the item stock list (MM-UC-009). Every read is the signed-in company's.</summary>
public interface IItemListRepository
{
    /// <summary>
    /// The items that match the filter with on hand (<c>mm_onhand</c>, item + warehouse) and the month's invoice qty, item class then
    /// item code, at most <see cref="ItemListFilter.Rows"/>.
    /// </summary>
    Task<IReadOnlyList<ItemStockListRow>> FindAsync(
        ItemListFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Item stock list (MM-UC-009): the rows the screen, PDF and Excel show (MM-BR-651, MM-BR-652). Read only.</summary>
public sealed class ItemListService(
    IItemListRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext, IBusinessClock clock)
{
    public async Task<IReadOnlyList<ItemListRowDto>> RowsAsync(ItemListQuery query, CancellationToken cancellationToken)
    {
        var filter = FilterOf(query);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await repository.FindAsync(filter, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return
        [
            .. ItemStockListRules.Order(rows).Select(r => new ItemListRowDto(
                r.ItemId, r.ItemCd, r.ItemName, r.ItemClass, r.Unused, r.OnhandQty, r.SoUsdPrc, r.UsdPrc, r.SalesQty, r.Location,
                r.UpcCode, r.HasImage)),
        ];
    }

    /// <summary>The month of the sales qty: today's in the company time zone (MM-BR-652).</summary>
    public (DateOnly From, DateOnly To) SalesMonth() => ItemStockListRules.SalesMonthOf(clock.Today());

    /// <summary>The filter of the query with the defaults of MM-BR-651.</summary>
    public ItemListFilter FilterOf(ItemListQuery query)
    {
        var (from, to) = SalesMonth();
        return new ItemListFilter(
            Clean(query.ItemType) ?? ItemStockListRules.DefaultItemType,
            Clean(query.ItemClass),
            Clean(query.ItemCd)?.ToUpperInvariant(),
            ItemStockListRules.ValidFlagOf(query.ValidFlag),
            ItemStockListRules.RangeOf(OptionOf(query.StockOption)),
            query.WarehouseId,
            ItemStockListRules.RowsOf(query.Rows),
            from,
            to);
    }

    private static DomainStockViewOption OptionOf(StockViewOption? option) => option switch
    {
        StockViewOption.Minus => DomainStockViewOption.Minus,
        StockViewOption.Zero => DomainStockViewOption.Zero,
        StockViewOption.MinusZero => DomainStockViewOption.MinusZero,
        _ => DomainStockViewOption.All,
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
