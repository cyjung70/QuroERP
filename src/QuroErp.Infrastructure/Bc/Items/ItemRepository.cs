using System.Data;
using Dapper;
using QuroErp.Application.Bc.Items;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Items;

internal sealed class ItemRepository : IItemRepository
{
    private const string Columns = """
        id, item_cd, item_name, item_name2, item_desc, type AS item_type, unit, class AS item_class, valid_flag, usd_prc, so_usd_prc,
        upc_code, location, reorder_point, memo1, memo2, memo3, memo4, memo5, item_grade, taxable, vat_kind, plating, item_group_cd,
        mvg_cost, onhand_qty, stk_val, created_at, created_by, updated_at, updated_by, lot_managed, lot_managed_from,
        location_managed, show_components
        """;

    private const string SelectById = "SELECT " + Columns + " FROM bc_item WHERE company_id = @CompanyId AND id = @Id";

    private const string SelectByIdForUpdate = SelectById + " FOR UPDATE";

    private const string SelectCodeExists = "SELECT EXISTS (SELECT 1 FROM bc_item WHERE company_id = @CompanyId AND item_cd = @ItemCd)";

    private const string SelectExistingCodes = "SELECT item_cd FROM bc_item WHERE company_id = @CompanyId AND item_cd = ANY(@ItemCds)";

    // Item class, item code order as in the list (class NULLS FIRST): stored text is never blank, so '' sorts as null
    private const string FromAfterCurrent = """
         FROM bc_item, (SELECT coalesce(class, '') AS cur_class, item_cd AS cur_cd FROM bc_item WHERE company_id = @CompanyId AND id = @Id) cur
        """;

    private const string SelectNext = "SELECT " + Columns + FromAfterCurrent + """

        WHERE company_id = @CompanyId AND (coalesce(class, ''), item_cd) > (cur.cur_class, cur.cur_cd)
        ORDER BY coalesce(class, ''), item_cd
        LIMIT 1
        """;

    private const string SelectPrevious = "SELECT " + Columns + FromAfterCurrent + """

        WHERE company_id = @CompanyId AND (coalesce(class, ''), item_cd) < (cur.cur_class, cur.cur_cd)
        ORDER BY coalesce(class, '') DESC, item_cd DESC
        LIMIT 1
        """;

    private const string SearchCondition = """
        WHERE company_id = @CompanyId
          AND (@ItemCdPattern IS NULL OR item_cd ILIKE @ItemCdPattern ESCAPE '\')
          AND (@NamePattern IS NULL OR item_name ILIKE @NamePattern ESCAPE '\' OR item_name2 ILIKE @NamePattern ESCAPE '\')
          AND (@ItemClass IS NULL OR class = @ItemClass)
          AND (@ValidFlag IS NULL OR valid_flag = @ValidFlag)
          AND (@QueryPattern IS NULL OR item_cd ILIKE @QueryPattern ESCAPE '\' OR item_name ILIKE @QueryPattern ESCAPE '\'
               OR item_name2 ILIKE @QueryPattern ESCAPE '\')
          AND (@ItemType IS NULL OR type = @ItemType)
        """;

    private const string Search = "SELECT " + Columns + " FROM bc_item " + SearchCondition + """

        ORDER BY class NULLS FIRST, item_cd
        LIMIT @Limit OFFSET @Offset
        """;

    private const string Count = "SELECT count(*) FROM bc_item " + SearchCondition;

    // MM-BR-363: a new item gets its system lot '*' in the same statement, both of the company (TASK-CORE-095)
    private const string Insert = """
        WITH item AS (
        INSERT INTO bc_item (company_id, item_cd, item_name, item_name2, item_desc, type, unit, class, valid_flag, usd_prc, so_usd_prc, upc_code,
                             location, reorder_point, memo1, memo2, memo3, memo4, memo5, item_grade, taxable, vat_kind, plating,
                             item_group_cd, mvg_cost, onhand_qty, stk_val, lot_managed, lot_managed_from, location_managed,
                             show_components, created_by, updated_by)
        VALUES (@CompanyId, @ItemCd, @ItemName, @ItemName2, @ItemDesc, @ItemType, @Unit, @ItemClass, @ValidFlag, @UsdPrc, @SoUsdPrc, @UpcCode,
                @Location, @ReorderPoint, @Memo1, @Memo2, @Memo3, @Memo4, @Memo5, @ItemGrade, @Taxable, @VatKind, @Plating,
                @ItemGroupCd, @MvgCost, @OnhandQty, @StkVal, @LotManaged, @LotManagedFrom, @LocationManaged, @ShowComponents,
                @UserId, @UserId)
        RETURNING id
        ), lot AS (
        INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by) SELECT @CompanyId, id, '*', @UserId, @UserId FROM item
        )
        SELECT id FROM item
        """;

    // Moving average cost, stock quantity and value are left alone (MM-BR-804, MM-BR-805)
    private const string Update = """
        UPDATE bc_item
        SET item_name = @ItemName, item_name2 = @ItemName2, item_desc = @ItemDesc, type = @ItemType, unit = @Unit, class = @ItemClass,
            valid_flag = @ValidFlag, usd_prc = @UsdPrc, so_usd_prc = @SoUsdPrc, upc_code = @UpcCode, location = @Location,
            reorder_point = @ReorderPoint, memo1 = @Memo1, memo2 = @Memo2, memo3 = @Memo3, memo4 = @Memo4, memo5 = @Memo5,
            item_grade = @ItemGrade, taxable = @Taxable, vat_kind = @VatKind, item_group_cd = @ItemGroupCd,
            lot_managed = @LotManaged, lot_managed_from = @LotManagedFrom, location_managed = @LocationManaged,
            show_components = @ShowComponents, updated_at = now(), updated_by = @UserId
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    // The system lot '*' goes with the item; foreign keys are checked at the end of the statement
    private const string Delete = """
        WITH lot AS (
        DELETE FROM mm_lot
        WHERE company_id = @CompanyId AND item_id = @Id AND lot_no = '*'
          AND EXISTS (SELECT 1 FROM bc_item WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt)
        )
        DELETE FROM bc_item WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    // MM-BR-806: stock in any warehouse, stock movements, set parent or component, of the company (TASK-CORE-095)
    private const string SelectTypeLocked = """
        SELECT EXISTS (SELECT 1 FROM mm_onhand WHERE company_id = @CompanyId AND item_id = @Id AND onhand_qty <> 0)
            OR EXISTS (SELECT 1 FROM mm_goods_movement WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_bom WHERE company_id = @CompanyId AND (parent_item_id = @Id OR child_item_id = @Id))
        """;

    // MM-BR-807: every table that refers to the item, except its translations (deleted with it)
    private const string SelectInUse = """
        SELECT EXISTS (SELECT 1 FROM bc_item WHERE company_id = @CompanyId AND id = @Id AND alternate_item_group_id IS NOT NULL)
            OR EXISTS (SELECT 1 FROM bc_sales_price WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM bc_purchase_price WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM bc_cart_item WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_purchase_order_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_goods_receipt_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_goods_issue_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_goods_return_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_unplanned_receipt_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_stock_count_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_stock_transfer_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_purchase_simulation_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_goods_movement WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_monthly_inventory WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM mm_onhand WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_sales_order_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_shipment_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_sales_invoice_line WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_bom WHERE company_id = @CompanyId AND (parent_item_id = @Id OR child_item_id = @Id))
            OR EXISTS (SELECT 1 FROM mm_lot WHERE company_id = @CompanyId AND item_id = @Id AND lot_no <> '*')
            OR EXISTS (SELECT 1 FROM sd_mrp_part WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_mrp_product WHERE company_id = @CompanyId AND item_id = @Id)
            OR EXISTS (SELECT 1 FROM sd_production_result_line WHERE company_id = @CompanyId AND item_id = @Id)
        """;

    // MM-BR-820, SD-BR-607: own image first, then the item group's plating R or empty, then by item code; legacy Clear left empty images.
    // The group is looked up in the item's company only (TASK-CORE-095). A code that is no item is read as an item group code, so
    // the item catalog card of a group without a plating R item still gets the group image (SD-BR-607, TASK-SD-033)
    private const string SelectImage = """
        WITH k AS (
            SELECT coalesce((SELECT coalesce(item_group_cd, item_cd) FROM bc_item WHERE company_id = @CompanyId AND item_cd = @ItemCd),
                            @ItemCd) AS group_cd
        )
        SELECT g.img
        FROM bc_item g, k
        WHERE g.company_id = @CompanyId AND octet_length(g.img) > 0
          AND (g.item_cd = @ItemCd OR coalesce(g.item_group_cd, g.item_cd) = k.group_cd)
        ORDER BY g.item_cd = @ItemCd DESC, coalesce(g.plating, '') IN ('', 'R') DESC, g.item_cd
        LIMIT 1
        """;

    // MM-BR-822: the whole value is replaced; updated_at is kept so an open item form can still be saved
    private const string UpdateImage = "UPDATE bc_item SET img = @Image WHERE company_id = @CompanyId AND item_cd = @ItemCd";

    // MM-BR-815: item code order as ordinal text, so the numbering does not depend on the database collation
    private const string SelectForBarcode = """
        SELECT id, item_cd, item_name, so_usd_prc, upc_code
        FROM bc_item
        WHERE company_id = @CompanyId AND class = @ItemClass AND (@ValidFlag IS NULL OR valid_flag = @ValidFlag)
        ORDER BY item_cd COLLATE "C"
        """;

    private const string SelectForBarcodeForUpdate = SelectForBarcode + " FOR UPDATE";

    private const string SelectBarcodeOwners = """
        SELECT upc_code, item_cd
        FROM bc_item
        WHERE company_id = @CompanyId AND upc_code = ANY(@UpcCodes) AND NOT (id = ANY(@ExceptIds))
        """;

    // Cleared first so barcodes can move between the given items without hitting ux_bc_item_company_id_upc_code (MM-BR-817)
    private const string ClearBarcodes = "UPDATE bc_item SET upc_code = NULL WHERE company_id = @CompanyId AND id = ANY(@Ids)";

    private const string UpdateBarcodes = """
        UPDATE bc_item i
        SET upc_code = b.upc_code, updated_at = now(), updated_by = @UserId
        FROM unnest(@Ids, @UpcCodes) AS b (id, upc_code)
        WHERE i.company_id = @CompanyId AND i.id = b.id
        """;

    public async Task<IReadOnlyList<ItemBarcodeRow>> ListForBarcodeAsync(
        string itemClass, string? validFlag, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ItemBarcodeRow>(CompanySql.Command(
            forUpdate ? SelectForBarcodeForUpdate : SelectForBarcode,
            companyId,
            new { ItemClass = itemClass, ValidFlag = validFlag },
            transaction,
            cancellationToken))).ToList();

    public async Task<IReadOnlyList<ItemBarcodeOwner>> FindBarcodeOwnersAsync(
        IReadOnlyCollection<string> upcCodes, IReadOnlyCollection<long> exceptIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ItemBarcodeOwner>(CompanySql.Command(
            SelectBarcodeOwners,
            companyId,
            new { UpcCodes = upcCodes.ToArray(), ExceptIds = exceptIds.ToArray() },
            transaction,
            cancellationToken))).ToList();

    public async Task SaveBarcodesAsync(
        IReadOnlyList<(long Id, string UpcCode)> barcodes, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = barcodes.Select(b => b.Id).ToArray();
        await transaction.Connection!.ExecuteAsync(
            CompanySql.Command(ClearBarcodes, companyId, new { Ids = ids }, transaction, cancellationToken));
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateBarcodes,
            companyId,
            new { Ids = ids, UpcCodes = barcodes.Select(b => b.UpcCode).ToArray(), UserId = updatedBy },
            transaction,
            cancellationToken));
    }

    public Task<byte[]?> FindImageAsync(string itemCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<byte[]?>(
            CompanySql.Command(SelectImage, companyId, new { ItemCd = itemCd }, transaction, cancellationToken));

    public async Task<bool> SaveImageAsync(string itemCd, byte[]? image, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(
            CompanySql.Command(UpdateImage, companyId, new { ItemCd = itemCd, Image = image }, transaction, cancellationToken)) == 1;

    public async Task<ItemRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(CompanySql.Command(
            forUpdate ? SelectByIdForUpdate : SelectById, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToItemRow();
    }

    public Task<bool> CodeExistsAsync(string itemCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectCodeExists, companyId, new { ItemCd = itemCd }, transaction, cancellationToken));

    public async Task<IReadOnlyList<string>> FindExistingCodesAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<string>(
            CompanySql.Command(SelectExistingCodes, companyId, new { ItemCds = itemCds.ToArray() }, transaction, cancellationToken))).ToList();

    public async Task<(IReadOnlyList<ItemRow> Items, int Total)> SearchAsync(
        ItemSearch search, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parameters = new
        {
            ItemCdPattern = string.IsNullOrWhiteSpace(search.ItemCd) ? null : EscapeLike(search.ItemCd.Trim()) + "%",
            NamePattern = string.IsNullOrWhiteSpace(search.ItemName) ? null : "%" + EscapeLike(search.ItemName.Trim()) + "%",
            ItemClass = string.IsNullOrWhiteSpace(search.ItemClass) ? null : search.ItemClass.Trim(),
            ValidFlag = string.IsNullOrWhiteSpace(search.ValidFlag) ? null : search.ValidFlag.Trim(),
            QueryPattern = string.IsNullOrWhiteSpace(search.Query) ? null : "%" + EscapeLike(search.Query.Trim()) + "%",
            ItemType = string.IsNullOrWhiteSpace(search.ItemType) ? null : search.ItemType.Trim(),
            search.Limit,
            search.Offset,
        };
        var rows = await transaction.Connection!.QueryAsync<Row>(
            CompanySql.Command(Search, companyId, parameters, transaction, cancellationToken));
        var total = await transaction.Connection!.ExecuteScalarAsync<int>(
            CompanySql.Command(Count, companyId, parameters, transaction, cancellationToken));
        return (rows.Select(r => r.ToItemRow()).ToList(), total);
    }

    public Task<long> InsertAsync(Item item, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(
            CompanySql.Command(Insert, companyId, Parameters(item, createdBy, null), transaction, cancellationToken));

    public async Task<bool> UpdateAsync(
        Item item, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update, companyId, Parameters(item, updatedBy, expectedUpdatedAt), transaction, cancellationToken)) == 1;

    public Task<bool> IsTypeLockedAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectTypeLocked, companyId, new { Id = id }, transaction, cancellationToken));

    public async Task<ItemRow?> FindAdjacentAsync(long id, bool forward, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(CompanySql.Command(
            forward ? SelectNext : SelectPrevious, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToItemRow();
    }

    public Task<bool> IsInUseAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectInUse, companyId, new { Id = id }, transaction, cancellationToken));

    public async Task<bool> DeleteAsync(long id, DateTimeOffset expectedUpdatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete,
            companyId,
            // Npgsql only accepts UTC values for timestamptz parameters
            new { Id = id, ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime },
            transaction,
            cancellationToken)) == 1;

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DynamicParameters Parameters(Item item, string userId, DateTimeOffset? expectedUpdatedAt)
    {
        var f = item.Fields;
        var parameters = new DynamicParameters(new
        {
            item.Id,
            item.ItemCd,
            f.ItemName,
            f.ItemName2,
            f.ItemDesc,
            f.ItemType,
            f.Unit,
            f.ItemClass,
            f.ValidFlag,
            f.UsdPrc,
            f.SoUsdPrc,
            f.UpcCode,
            f.Location,
            f.ReorderPoint,
            f.Memo1,
            f.Memo2,
            f.Memo3,
            f.Memo4,
            f.Memo5,
            f.ItemGrade,
            f.Taxable,
            f.VatKind,
            item.Plating,
            item.ItemGroupCd,
            item.MvgCost,
            item.OnhandQty,
            item.StkVal,
            item.LotManaged,
            item.LotManagedFrom,
            item.LocationManaged,
            item.ShowComponents,
            UserId = userId,
        });
        if (expectedUpdatedAt is { } expected)
        {
            parameters.Add("ExpectedUpdatedAt", expected.UtcDateTime);
        }
        return parameters;
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id,
        string ItemCd,
        string? ItemName,
        string? ItemName2,
        string? ItemDesc,
        string? ItemType,
        string? Unit,
        string? ItemClass,
        string? ValidFlag,
        decimal? UsdPrc,
        decimal? SoUsdPrc,
        string? UpcCode,
        string? Location,
        decimal? ReorderPoint,
        string? Memo1,
        string? Memo2,
        string? Memo3,
        string? Memo4,
        string? Memo5,
        string? ItemGrade,
        bool Taxable,
        string VatKind,
        string? Plating,
        string? ItemGroupCd,
        decimal? MvgCost,
        decimal? OnhandQty,
        decimal? StkVal,
        DateTime CreatedAt,
        string CreatedBy,
        DateTime UpdatedAt,
        string UpdatedBy,
        bool LotManaged,
        DateOnly? LotManagedFrom,
        bool LocationManaged,
        bool ShowComponents)
    {
        public ItemRow ToItemRow() => new(
            Id, ItemCd, ItemName, ItemName2, ItemDesc, ItemType, Unit, ItemClass, ValidFlag, UsdPrc, SoUsdPrc, UpcCode, Location,
            ReorderPoint, Memo1, Memo2, Memo3, Memo4, Memo5, ItemGrade, Taxable, VatKind, Plating, ItemGroupCd, MvgCost, OnhandQty, StkVal,
            Utc(CreatedAt), CreatedBy, Utc(UpdatedAt), UpdatedBy, LotManaged, LotManagedFrom, LocationManaged, ShowComponents);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
