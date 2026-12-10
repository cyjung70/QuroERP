using System.Data;
using Dapper;
using QuroErp.Application.Bc.PurchasePrices;
using QuroErp.Domain.Bc.PurchasePrices;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.PurchasePrices;

internal sealed class PurchasePriceRepository : IPurchasePriceRepository
{
    // A transaction-scoped advisory lock per company and price group: a group has no parent row to lock (TASK-CORE-095)
    private const string LockGroup = "SELECT pg_advisory_xact_lock(hashtext('bc_purchase_price:' || @CompanyId || ':' || @VendorPrice))";

    private const string SelectByGroup = """
        SELECT p.id, p.item_id, i.item_cd, i.item_name, p.purchase_prc, i.usd_prc AS std_prc, p.updated_at
        FROM bc_purchase_price p
        JOIN bc_item i ON i.id = p.item_id AND i.company_id = @CompanyId
        WHERE p.company_id = @CompanyId AND p.vendor_price = @VendorPrice
        ORDER BY i.item_cd
        """;

    private const string SelectItems = "SELECT id, item_cd, type AS item_type, valid_flag FROM bc_item WHERE company_id = @CompanyId AND item_cd = ANY(@ItemCds)";

    private const string Insert = """
        INSERT INTO bc_purchase_price (company_id, vendor_price, item_id, purchase_prc, created_by, updated_by)
        VALUES (@CompanyId, @VendorPrice, @ItemId, @PurchasePrc, @By, @By)
        """;

    private const string Update = """
        UPDATE bc_purchase_price
        SET item_id = @ItemId, purchase_prc = @PurchasePrc, updated_at = now(), updated_by = @By
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    private const string Delete = "DELETE FROM bc_purchase_price WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt";

    public Task LockGroupAsync(string vendorPrice, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            LockGroup, companyId, new { VendorPrice = vendorPrice }, transaction, cancellationToken));

    public async Task<IReadOnlyList<PurchasePriceRow>> FindByGroupAsync(
        string vendorPrice, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, long ItemId, string ItemCd, string? ItemName, decimal PurchasePrc, decimal? StdPrc, DateTime UpdatedAt)>(
            CompanySql.Command(SelectByGroup, companyId, new { VendorPrice = vendorPrice }, transaction, cancellationToken)))
        .Select(r => new PurchasePriceRow(r.Id, r.ItemId, r.ItemCd, r.ItemName, r.PurchasePrc, r.StdPrc, Utc(r.UpdatedAt)))
        .ToList();

    public async Task<IReadOnlyList<PurchasePriceItem>> FindItemsAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        itemCds.Count == 0
            ? []
            : (await transaction.Connection!.QueryAsync<(long Id, string ItemCd, string? ItemType, string? ValidFlag)>(
                CompanySql.Command(SelectItems, companyId, new { ItemCds = itemCds.ToArray() }, transaction, cancellationToken)))
            .Select(r => new PurchasePriceItem(r.Id, r.ItemCd, r.ItemType, r.ValidFlag))
            .ToList();

    public Task InsertAsync(string vendorPrice, PurchasePriceWrite row, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert, companyId, new { VendorPrice = vendorPrice, row.ItemId, row.PurchasePrc, By = user }, transaction, cancellationToken));

    public async Task<bool> UpdateAsync(
        PurchasePriceWrite row, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new { row.Id, row.ItemId, row.PurchasePrc, By = user, ExpectedUpdatedAt = updatedAt.UtcDateTime },
            transaction,
            cancellationToken)) == 1;

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, ExpectedUpdatedAt = updatedAt.UtcDateTime }, transaction, cancellationToken)) == 1;

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
