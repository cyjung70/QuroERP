using System.Data;
using Dapper;
using QuroErp.Application.Bc.SalesPrices;
using QuroErp.Domain.Bc.SalesPrices;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.SalesPrices;

internal sealed class SalesPriceRepository : ISalesPriceRepository
{
    // A transaction-scoped advisory lock per company and price level: a level has no parent row to lock (TASK-CORE-095)
    private const string LockLevel = "SELECT pg_advisory_xact_lock(hashtext('bc_sales_price:' || @CompanyId || ':' || @PriceLevel))";

    private const string SelectByLevel = """
        SELECT p.id, p.item_id, i.item_cd, i.item_name, p.sales_prc, i.so_usd_prc AS std_prc, p.updated_at
        FROM bc_sales_price p
        JOIN bc_item i ON i.id = p.item_id AND i.company_id = @CompanyId
        WHERE p.company_id = @CompanyId AND p.price_level = @PriceLevel
        ORDER BY i.item_cd
        """;

    private const string SelectItems = "SELECT id, item_cd, type AS item_type, valid_flag FROM bc_item WHERE company_id = @CompanyId AND item_cd = ANY(@ItemCds)";

    private const string Insert = """
        INSERT INTO bc_sales_price (company_id, price_level, item_id, sales_prc, created_by, updated_by)
        VALUES (@CompanyId, @PriceLevel, @ItemId, @SalesPrc, @By, @By)
        """;

    private const string Update = """
        UPDATE bc_sales_price
        SET item_id = @ItemId, sales_prc = @SalesPrc, updated_at = now(), updated_by = @By
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    private const string Delete = "DELETE FROM bc_sales_price WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt";

    public Task LockLevelAsync(string priceLevel, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            LockLevel, companyId, new { PriceLevel = priceLevel }, transaction, cancellationToken));

    public async Task<IReadOnlyList<SalesPriceRow>> FindByLevelAsync(
        string priceLevel, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, long ItemId, string ItemCd, string? ItemName, decimal SalesPrc, decimal? StdPrc, DateTime UpdatedAt)>(
            CompanySql.Command(SelectByLevel, companyId, new { PriceLevel = priceLevel }, transaction, cancellationToken)))
        .Select(r => new SalesPriceRow(r.Id, r.ItemId, r.ItemCd, r.ItemName, r.SalesPrc, r.StdPrc, Utc(r.UpdatedAt)))
        .ToList();

    public async Task<IReadOnlyList<SalesPriceItem>> FindItemsAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        itemCds.Count == 0
            ? []
            : (await transaction.Connection!.QueryAsync<(long Id, string ItemCd, string? ItemType, string? ValidFlag)>(
                CompanySql.Command(SelectItems, companyId, new { ItemCds = itemCds.ToArray() }, transaction, cancellationToken)))
            .Select(r => new SalesPriceItem(r.Id, r.ItemCd, r.ItemType, r.ValidFlag))
            .ToList();

    public Task InsertAsync(string priceLevel, SalesPriceWrite row, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert, companyId, new { PriceLevel = priceLevel, row.ItemId, row.SalesPrc, By = user }, transaction, cancellationToken));

    public async Task<bool> UpdateAsync(
        SalesPriceWrite row, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new { row.Id, row.ItemId, row.SalesPrc, By = user, ExpectedUpdatedAt = updatedAt.UtcDateTime },
            transaction,
            cancellationToken)) == 1;

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, ExpectedUpdatedAt = updatedAt.UtcDateTime }, transaction, cancellationToken)) == 1;

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
