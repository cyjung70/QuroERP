using System.Data;
using Dapper;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Domain.Bc.SetItems;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.SetItems;

internal sealed class SetItemRepository : ISetItemRepository
{
    private const string ItemColumns = "id, item_cd, item_name, type AS item_type, valid_flag, lot_managed";

    private const string SelectItem = "SELECT " + ItemColumns + " FROM bc_item WHERE company_id = @CompanyId AND item_cd = @ItemCd";

    // The same row lock the inventory service takes before expanding the set (inventory.md step 0)
    private const string SelectItemForUpdate = SelectItem + " FOR UPDATE";

    private const string SelectItems = "SELECT " + ItemColumns + " FROM bc_item WHERE company_id = @CompanyId AND item_cd = ANY(@ItemCds)";

    private const string SelectComponents = """
        SELECT b.id, b.seq, b.child_item_id AS item_id, i.item_cd, i.item_name, i.unit, b.child_qty AS qty, b.updated_at
        FROM sd_bom b
        JOIN bc_item i ON i.id = b.child_item_id AND i.company_id = @CompanyId
        WHERE b.company_id = @CompanyId AND b.parent_item_id = @SetItemId
        ORDER BY b.seq
        """;

    // Set item download (SD-BR-510); the component's own unit
    private const string ComponentListFrom = """
        FROM sd_bom b
        JOIN bc_item s ON s.id = b.parent_item_id AND s.company_id = @CompanyId
        JOIN bc_item i ON i.id = b.child_item_id AND i.company_id = @CompanyId
        WHERE b.company_id = @CompanyId
          AND s.type = ANY(@SetTypes)
          AND (@Pattern IS NULL OR s.item_cd ILIKE @Pattern ESCAPE '\')
        """;

    private const string SelectComponentList =
        "SELECT s.item_cd AS set_item_cd, b.seq, i.item_cd, i.item_name, i.unit, b.child_qty AS qty " + ComponentListFrom
        + " ORDER BY s.item_cd, b.seq LIMIT @Limit OFFSET @Offset";

    private const string CountComponentList = "SELECT count(*) " + ComponentListFrom;

    private const string Insert = """
        INSERT INTO sd_bom (company_id, parent_item_id, seq, child_item_id, child_qty, created_by, updated_by)
        VALUES (@CompanyId, @SetItemId, @Seq, @ComponentItemId, @Qty, @By, @By)
        """;

    private const string Update = """
        UPDATE sd_bom
        SET child_item_id = @ComponentItemId, child_qty = @Qty, updated_at = now(), updated_by = @By
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    private const string Delete = "DELETE FROM sd_bom WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt";

    public async Task<(IReadOnlyList<SetComponentListRow> Rows, int Total)> SearchComponentsAsync(
        SetComponentSearch search, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // LIMIT NULL is LIMIT ALL in PostgreSQL: the XLSX export reads every row
        var parameters = new
        {
            Pattern = search.SetItemCdPrefix is null ? null : EscapeLike(search.SetItemCdPrefix) + "%",
            SetTypes = search.SetTypes.ToArray(),
            search.Offset,
            search.Limit,
        };
        var rows = (await transaction.Connection!.QueryAsync<SetComponentListRow>(
            CompanySql.Command(SelectComponentList, companyId, parameters, transaction, cancellationToken))).ToList();
        var total = await transaction.Connection!.ExecuteScalarAsync<int>(
            CompanySql.Command(CountComponentList, companyId, parameters, transaction, cancellationToken));
        return (rows, total);
    }

    public Task<SetItemCandidate?> FindItemAsync(string itemCd, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<SetItemCandidate?>(CompanySql.Command(
            forUpdate ? SelectItemForUpdate : SelectItem, companyId, new { ItemCd = itemCd }, transaction, cancellationToken));

    public async Task<IReadOnlyList<SetItemCandidate>> FindItemsAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        itemCds.Count == 0
            ? []
            : (await transaction.Connection!.QueryAsync<SetItemCandidate>(CompanySql.Command(
                SelectItems, companyId, new { ItemCds = itemCds.ToArray() }, transaction, cancellationToken))).ToList();

    public async Task<IReadOnlyList<SetComponentRow>> FindComponentsAsync(
        long setItemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, int Seq, long ItemId, string ItemCd, string? ItemName, string? Unit, decimal Qty, DateTime UpdatedAt)>(
            CompanySql.Command(SelectComponents, companyId, new { SetItemId = setItemId }, transaction, cancellationToken)))
        .Select(r => new SetComponentRow(r.Id, r.Seq, r.ItemId, r.ItemCd, r.ItemName, r.Unit, r.Qty, Utc(r.UpdatedAt)))
        .ToList();

    public Task InsertAsync(
        long setItemId, int seq, long componentItemId, decimal qty, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert,
            companyId,
            new { SetItemId = setItemId, Seq = seq, ComponentItemId = componentItemId, Qty = qty, By = user },
            transaction,
            cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, long componentItemId, decimal qty, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new { Id = id, ComponentItemId = componentItemId, Qty = qty, By = user, ExpectedUpdatedAt = updatedAt.UtcDateTime },
            transaction,
            cancellationToken)) == 1;

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, ExpectedUpdatedAt = updatedAt.UtcDateTime }, transaction, cancellationToken)) == 1;

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
