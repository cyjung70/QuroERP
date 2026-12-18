using System.Data;
using Dapper;
using QuroErp.Application.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Infrastructure.Mm.Inventory;
using QuroErp.Domain.Common;

namespace QuroErp.Infrastructure.Mm.GoodsReceipts;

/// <summary>
/// Goods receipts of the signed-in company (TASK-CORE-097). Vendors, items, warehouses, purchase order lines and Lots are looked up in
/// the company, so another company's id is not found.
/// </summary>
internal sealed class GoodsReceiptRepository : IGoodsReceiptRepository
{
    // Migrated rows may lack a vendor, date or amounts; they read as zero, and a missing date as the creation day. A draft's empty
    // receipt date stays empty until its confirmation (BC-BR-604)
    private const string HeaderColumns = """
        g.id, g.gr_no, coalesce(g.vendor_id, 0) AS vendor_id, v.v_name AS vendor_name,
        CASE WHEN g.confirm_status = 'DR' THEN g.gr_dt ELSE coalesce(g.gr_dt, g.created_at::date) END AS gr_dt,
        g.warehouse_id, g.ref_no, g.remarks, g.currency_code, g.exchange_rate, g.supply_amt, g.tax_amt,
        coalesce(g.tot_gr_amt, 0) AS tot_gr_amt, g.tot_base_amt, g.updated_at, g.created_at, g.created_by, g.updated_by, g.tax_included,
        g.confirm_status
        """;

    // Only item receipts; expense receipts (type EXPENSE) are not part of the MVP
    private const string Search = """
        SELECT g.id, g.gr_no, CASE WHEN g.confirm_status = 'DR' THEN g.gr_dt ELSE coalesce(g.gr_dt, g.created_at::date) END AS gr_dt,
               coalesce(g.vendor_id, 0) AS vendor_id, v.v_name AS vendor_name,
               g.currency_code, coalesce(g.tot_gr_amt, 0) AS tot_gr_amt,
               EXISTS (SELECT 1 FROM mm_goods_receipt_line l
                       WHERE l.company_id = g.company_id AND l.goods_receipt_id = g.id AND l.invoiced_qty <> 0) AS any_invoiced,
               NOT EXISTS (SELECT 1 FROM mm_goods_receipt_line l
                           WHERE l.company_id = g.company_id AND l.goods_receipt_id = g.id
                             AND coalesce(l.gr_qty, 0) - l.returned_qty - l.invoiced_qty <> 0) AS all_invoiced,
               g.confirm_status
        FROM mm_goods_receipt g LEFT JOIN bc_vendor v ON v.id = g.vendor_id
        WHERE g.company_id = @CompanyId AND coalesce(g.type, 'ITEM') = 'ITEM'
          AND (@GrNo::varchar IS NULL OR starts_with(g.gr_no, @GrNo))
          AND (@VendorId::bigint IS NULL OR g.vendor_id = @VendorId)
          AND (@FromDt::date IS NULL OR g.gr_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR g.gr_dt <= @ToDt)
        ORDER BY g.gr_dt DESC NULLS LAST, g.gr_no DESC
        LIMIT @Limit
        """;

    private const string Find = $"""
        SELECT {HeaderColumns}
        FROM mm_goods_receipt g LEFT JOIN bc_vendor v ON v.id = g.vendor_id
        WHERE g.company_id = @CompanyId AND g.id = @Id
        """;

    private const string Lock = "SELECT id FROM mm_goods_receipt WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, coalesce(l.item_id, 0) AS item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit,
               l.warehouse_id, w.warehouse_code, l.lot_id, lot.lot_no, coalesce(l.gr_qty, 0) AS gr_qty, coalesce(l.gr_prc, 0) AS gr_prc,
               coalesce(l.gr_amt, 0) AS gr_amt, l.tax_code_id, t.tax_code, l.supply_amt, l.tax_amt, l.deductible,
               l.purchase_order_line_id, p.po_no, pl.seq AS po_seq, pl.po_qty, pl.receipt_qty AS po_received_qty,
               l.invoiced_qty, l.returned_qty, l.location_id, loc.location_code, lot.supplier_lot_no, lot.mfg_dt, lot.expiry_dt,
               l.pallet_qty
        FROM mm_goods_receipt_line l
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN bc_location loc ON loc.id = l.location_id
        LEFT JOIN mm_lot lot ON lot.id = l.lot_id
        LEFT JOIN bc_tax_code t ON t.id = l.tax_code_id
        LEFT JOIN mm_purchase_order_line pl ON pl.id = l.purchase_order_line_id
        LEFT JOIN mm_purchase_order p ON p.id = pl.purchase_order_id
        WHERE l.company_id = @CompanyId AND l.goods_receipt_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectVendor =
        "SELECT id, v_name, currency_code, tax_code_id, tax_included FROM bc_vendor WHERE company_id = @CompanyId AND id = @Id";

    private const string SelectItemTypes =
        "SELECT id, type AS item_type FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids) AND type IS NOT NULL";

    private const string SelectLotManagedItems =
        "SELECT id FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids) AND lot_managed";

    private const string SelectUsableWarehouses =
        "SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND id = ANY(@Ids) AND use_yn";

    private const string SelectDefaultWarehouse = """
        SELECT coalesce(
            (SELECT w.id FROM sys_app_user u JOIN bc_warehouse w ON w.id = u.default_warehouse_id
             WHERE u.company_id = @CompanyId AND u.userid = @User AND w.company_id = @CompanyId AND w.use_yn
               AND w.warehouse_type <> 'CONSIGNMENT'),
            (SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND is_default))
        """;

    private const string SelectOverReceiptMode =
        "SELECT over_receipt_mode FROM mm_inventory_setting WHERE company_id = @CompanyId LIMIT 1";

    // Orders first, in id order, so two receipts of the same orders cannot deadlock
    private const string LockOrders = """
        SELECT p.id FROM mm_purchase_order p
        WHERE p.company_id = @CompanyId
          AND p.id IN (SELECT purchase_order_id FROM mm_purchase_order_line WHERE company_id = @CompanyId AND id = ANY(@Ids))
        ORDER BY p.id
        FOR UPDATE
        """;

    // Migrated orders may lack a status; they read as approved (MM-BR-019)
    private const string SelectPoLines = """
        SELECT l.id, l.purchase_order_id, p.po_no, l.seq AS po_seq, coalesce(p.status, 'PO') AS status, coalesce(p.vendor_id, 0) AS vendor_id,
               p.currency_code, p.exchange_rate, coalesce(l.po_qty, 0) AS po_qty, coalesce(l.receipt_qty, 0) AS received_qty, p.tax_included
        FROM mm_purchase_order_line l JOIN mm_purchase_order p ON p.id = l.purchase_order_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
        """;

    private const string AddReceiptQty = """
        UPDATE mm_purchase_order_line
        SET receipt_qty = coalesce(receipt_qty, 0) + @Qty, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SelectPoQuantities = """
        SELECT p.id AS purchase_order_id, p.status, coalesce(l.po_qty, 0) AS po_qty, coalesce(l.receipt_qty, 0) AS received_qty
        FROM mm_purchase_order p JOIN mm_purchase_order_line l ON l.purchase_order_id = p.id
        WHERE p.company_id = @CompanyId AND p.id = ANY(@Ids)
        """;

    private const string SetPoStatus =
        "UPDATE mm_purchase_order SET status = @Status, updated_at = now(), updated_by = @User WHERE company_id = @CompanyId AND id = @Id";

    private const string SetStandardPrice =
        "UPDATE bc_item SET usd_prc = @Price, updated_at = now(), updated_by = @User WHERE company_id = @CompanyId AND id = @Id";

    private const string InsertHeader = """
        INSERT INTO mm_goods_receipt (company_id, gr_no, type, vendor_id, gr_dt, warehouse_id, ref_no, remarks, currency_code,
                                      exchange_rate, supply_amt, tax_amt, tot_gr_amt, tot_base_amt, business_place_id, tax_included,
                                      confirm_status, created_by, updated_by)
        VALUES (@CompanyId, @GrNo, 'ITEM', @VendorId, @GrDt, @WarehouseId, @RefNo, @Remarks, @CurrencyCode, @ExchangeRate, @SupplyAmt, @TaxAmt,
                @TotGrAmt, @TotBaseAmt, @BusinessPlaceId, @TaxIncluded, @ConfirmStatus, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE mm_goods_receipt
        SET gr_dt = @GrDt, warehouse_id = @WarehouseId, ref_no = @RefNo, remarks = @Remarks, currency_code = @CurrencyCode,
            exchange_rate = @ExchangeRate, supply_amt = @SupplyAmt, tax_amt = @TaxAmt, tot_gr_amt = @TotGrAmt, tot_base_amt = @TotBaseAmt,
            tax_included = @TaxIncluded, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteLines =
        "DELETE FROM mm_goods_receipt_line WHERE company_id = @CompanyId AND goods_receipt_id = @Id AND id = ANY(@Ids)";

    private const string UpdateLineAmounts = """
        UPDATE mm_goods_receipt_line
        SET supply_amt = @SupplyAmt, tax_amt = @TaxAmt
        WHERE company_id = @CompanyId AND id = @LineId AND goods_receipt_id = @Id
        """;

    // Location and Lot '*' until the stock posting sets the line's Location and Lot (a Service line keeps them)
    private const string InsertLine = $"""
        {StockKeys.EnsureStarRows}
        INSERT INTO mm_goods_receipt_line (company_id, goods_receipt_id, seq, item_id, item_name, warehouse_id, location_id, lot_id,
                                           gr_qty, gr_prc, gr_amt, tax_code_id, supply_amt, tax_amt, deductible, purchase_order_line_id,
                                           pallet_qty, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @ItemName, @WarehouseId, {StockKeys.StarLocationId}, coalesce(@LotId, {StockKeys.StarLotId}),
                @GrQty, @GrPrc, @GrAmt, @TaxCodeId, @SupplyAmt, @TaxAmt, @Deductible, @PurchaseOrderLineId, @PalletQty, @User, @User)
        """;

    private const string SetLineKey = """
        UPDATE mm_goods_receipt_line
        SET location_id = @LocationId, lot_id = @LotId
        WHERE company_id = @CompanyId AND goods_receipt_id = @Id AND seq = @Seq
        """;

    // MM-BR-364: Lot '*' has no attributes; MM-BR-367: the line that made the Lot
    private const string SetLotAttributes = """
        UPDATE mm_lot
        SET supplier_lot_no = @SupplierLotNo, mfg_dt = @MfgDt, expiry_dt = @ExpiryDt,
            goods_receipt_line_id = coalesce(@GoodsReceiptLineId, goods_receipt_line_id), updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @LotId AND lot_no <> '*'
        """;

    private const string UnlinkLots =
        "UPDATE mm_lot SET goods_receipt_line_id = NULL WHERE company_id = @CompanyId AND goods_receipt_line_id = ANY(@Ids)";

    private const string Touch = """
        UPDATE mm_goods_receipt SET updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string SelectOpenMovements = """
        SELECT m.id FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.mov_type = @MovType AND m.ref_key = @GrNo AND m.ref_seq = ANY(@Seqs)
          AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    // Lines go with the header (ON DELETE CASCADE)
    private const string Delete =
        "DELETE FROM mm_goods_receipt WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    // MM-BR-790: only a vendor return that is not void locks the receipt. The void returns of the receipt (All) or of its deleted
    // lines go with them, with their void Debit Memos; their stock movements and reversals stay in the ledger
    private const string DeleteVoidReturns = """
        DELETE FROM mm_supplier_invoice s
        WHERE s.company_id = @CompanyId AND s.type = 'DM' AND s.status = 'VO'
          AND s.vendor_return_id IN (SELECT r.id FROM mm_vendor_return r
                                     WHERE r.company_id = @CompanyId AND r.status = 'VO' AND r.goods_receipt_id = @Id
                                       AND (@All OR EXISTS (SELECT 1 FROM mm_vendor_return_line l
                                                            WHERE l.company_id = @CompanyId AND l.vendor_return_id = r.id
                                                              AND l.goods_receipt_line_id = ANY(@Ids))));
        DELETE FROM mm_vendor_return r
        WHERE r.company_id = @CompanyId AND r.status = 'VO' AND r.goods_receipt_id = @Id
          AND (@All OR EXISTS (SELECT 1 FROM mm_vendor_return_line l
                               WHERE l.company_id = @CompanyId AND l.vendor_return_id = r.id AND l.goods_receipt_line_id = ANY(@Ids)));
        """;

    private const string SelectOpenPoLines = """
        SELECT l.id AS purchase_order_line_id, p.id AS purchase_order_id, p.po_no, l.seq AS po_seq, coalesce(p.po_dt, p.created_at::date) AS po_dt,
               coalesce(l.item_id, 0) AS item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit, l.warehouse_id,
               coalesce(l.po_qty, 0) AS po_qty, coalesce(l.receipt_qty, 0) AS received_qty,
               coalesce(l.po_qty, 0) - coalesce(l.receipt_qty, 0) AS remaining_qty, coalesce(l.po_prc, 0) AS po_prc,
               coalesce(l.dc_rate, 0) AS dc_rate, l.tax_code_id, p.currency_code, p.exchange_rate,
               p.vendor_id, v.v_name AS vendor_name, coalesce(i.lot_managed, false) AS lot_managed,
               coalesce(i.location_managed, false) AS location_managed
        FROM mm_purchase_order_line l
        JOIN mm_purchase_order p ON p.id = l.purchase_order_id
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_vendor v ON v.id = p.vendor_id
        WHERE l.company_id = @CompanyId
          AND (@VendorId::bigint IS NULL OR p.vendor_id = @VendorId) AND (@PoNo::varchar IS NULL OR p.po_no = @PoNo)
          AND coalesce(p.status, 'PO') IN ('PO', 'RE')
          AND coalesce(l.po_qty, 0) - coalesce(l.receipt_qty, 0) > 0
        ORDER BY p.po_no, l.seq
        """;

    private const string SelectPdaPo = """
        SELECT p.vendor_id, p.status,
               (SELECT i.item_cd FROM bc_item i WHERE i.company_id = @CompanyId AND i.id = @ItemId) AS item_cd
        FROM mm_purchase_order p
        WHERE p.company_id = @CompanyId AND p.po_no = @PoNo
        """;

    public async Task<IReadOnlyList<GoodsReceiptSummaryRow>> SearchAsync(
        GoodsReceiptSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<GoodsReceiptSummaryRow>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                GrNo = string.IsNullOrWhiteSpace(query.GrNo) ? null : query.GrNo.Trim().ToUpperInvariant(),
                query.VendorId,
                query.FromDt,
                query.ToDt,
                Limit = limit,
            },
            transaction,
            cancellationToken))];

    public async Task<GoodsReceiptRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToGoodsReceiptRow();
    }

    public async Task<IReadOnlyList<GoodsReceiptLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<GoodsReceiptLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public Task<GoodsReceiptVendorRow?> FindVendorAsync(
        long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<GoodsReceiptVendorRow>(
            CompanySql.Command(SelectVendor, companyId, new { Id = vendorId }, transaction, cancellationToken));

    public async Task<IReadOnlyDictionary<long, string>> FindItemTypesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string ItemType)>(CompanySql.Command(
            SelectItemTypes, companyId, new { Ids = itemIds.ToArray() }, transaction, cancellationToken)))
        .ToDictionary(r => r.Id, r => r.ItemType);

    public async Task<IReadOnlySet<long>> FindLotManagedItemsAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectLotManagedItems, companyId, new { Ids = itemIds.ToArray() }, transaction, cancellationToken)))
        .ToHashSet();

    public async Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectUsableWarehouses, companyId, new { Ids = warehouseIds.ToArray() }, transaction, cancellationToken)))
        .ToHashSet();

    public Task<long?> FindDefaultWarehouseAsync(
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long?>(
            CompanySql.Command(SelectDefaultWarehouse, companyId, new { User = user }, transaction, cancellationToken));

    public Task<string?> FindOverReceiptModeAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<string?>(
            CompanySql.Command(SelectOverReceiptMode, companyId, null, transaction, cancellationToken));

    public async Task<IReadOnlyList<ReceiptPoLine>> LockPoLinesAsync(
        IReadOnlyCollection<long> purchaseOrderLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = purchaseOrderLineIds.ToArray();
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            LockOrders, companyId, new { Ids = ids }, transaction, cancellationToken));
        return [.. await transaction.Connection!.QueryAsync<ReceiptPoLine>(
            CompanySql.Command(SelectPoLines, companyId, new { Ids = ids }, transaction, cancellationToken))];
    }

    public Task AddReceiptQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByPoLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            AddReceiptQty, companyId, qtyByPoLine.Select(e => new { Id = e.Key, Qty = e.Value, User = user }),
            transaction, cancellationToken));

    public async Task<IReadOnlyList<(long PurchaseOrderId, string? Status, decimal PoQty, decimal ReceivedQty)>> FindPoQuantitiesAsync(
        IReadOnlyCollection<long> purchaseOrderIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<(long, string?, decimal, decimal)>(CompanySql.Command(
            SelectPoQuantities, companyId, new { Ids = purchaseOrderIds.ToArray() }, transaction, cancellationToken))];

    public Task SetPoStatusAsync(
        long purchaseOrderId, PoStatus status, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetPoStatus, companyId, new { Id = purchaseOrderId, Status = status.ToCode(), User = user }, transaction, cancellationToken));

    public Task SetStandardPricesAsync(
        IReadOnlyDictionary<long, decimal> priceByItem, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            SetStandardPrice, companyId, priceByItem.Select(e => new { Id = e.Key, Price = e.Value, User = user }),
            transaction, cancellationToken));

    public async Task<long> InsertAsync(
        string grNo, long businessPlaceId, GoodsReceiptWrite receipt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken, string confirmStatus = DocumentConfirmStatus.Confirmed)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId,
            HeaderParameters(receipt, user, new { GrNo = grNo, BusinessPlaceId = businessPlaceId, ConfirmStatus = confirmStatus }),
            transaction, cancellationToken));
        await InsertLinesAsync(id, receipt.Lines, user, companyId, transaction, cancellationToken);
        return id;
    }

    public async Task<bool> UpdateAsync(
        long id, GoodsReceiptWrite receipt, IReadOnlyCollection<long> deletedLineIds, DateTimeOffset updatedAt, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                UpdateHeader, companyId, HeaderParameters(receipt, user, new { Id = id, UpdatedAt = updatedAt }),
                transaction, cancellationToken)) == 0)
        {
            return false;
        }
        if (deletedLineIds.Count > 0)
        {
            await connection.ExecuteAsync(CompanySql.Command(
                DeleteVoidReturns, companyId, new { Id = id, All = false, Ids = deletedLineIds.ToArray() }, transaction, cancellationToken));
        }
        await connection.ExecuteAsync(CompanySql.Command(
            DeleteLines, companyId, new { Id = id, Ids = deletedLineIds.ToArray() }, transaction, cancellationToken));
        await connection.ExecuteAsync(CompanySql.CommandPerRow(
            UpdateLineAmounts,
            companyId,
            receipt.Lines.Where(l => l.Id is not null).Select(l => new { Id = id, LineId = l.Id, l.SupplyAmt, l.TaxAmt }),
            transaction,
            cancellationToken));
        await InsertLinesAsync(id, receipt.Lines.Where(l => l.Id is null), user, companyId, transaction, cancellationToken);
        return true;
    }

    public Task SetLineKeysAsync(
        long id, IReadOnlyDictionary<int, (long LocationId, long LotId)> keyBySeq,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            SetLineKey, companyId, keyBySeq.Select(e => new { Id = id, Seq = e.Key, e.Value.LocationId, e.Value.LotId }),
            transaction, cancellationToken));

    public Task SetLotAttributesAsync(
        IReadOnlyList<ReceiptLotWrite> lots, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            SetLotAttributes,
            companyId,
            lots.Select(l => new
            {
                l.LotId,
                l.Attributes.SupplierLotNo,
                l.Attributes.MfgDt,
                l.Attributes.ExpiryDt,
                l.GoodsReceiptLineId,
                User = user,
            }),
            transaction,
            cancellationToken));

    public Task UnlinkLotsAsync(
        IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UnlinkLots, companyId, new { Ids = lineIds.ToArray() }, transaction, cancellationToken));

    public async Task<bool> TouchAsync(
        long id, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Touch, companyId, new { Id = id, UpdatedAt = updatedAt, User = user }, transaction, cancellationToken)) == 1;

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string grNo, IReadOnlyCollection<int> seqs, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { MovType = MovementType.GoodsReceipt, GrNo = grNo, Seqs = seqs.ToArray() },
            transaction, cancellationToken))];

    public async Task<bool> DeleteAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            DeleteVoidReturns, companyId, new { Id = id, All = true, Ids = Array.Empty<long>() }, transaction, cancellationToken));
        return await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;
    }

    public async Task<IReadOnlyList<OpenPoLineDto>> FindOpenPoLinesAsync(
        long? vendorId, string? poNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenPoLineDto>(CompanySql.Command(
            SelectOpenPoLines, companyId, new { VendorId = vendorId, PoNo = poNo }, transaction, cancellationToken))];

    public Task<PdaPoRow?> FindPdaPoAsync(
        string poNo, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<PdaPoRow?>(CompanySql.Command(
            SelectPdaPo, companyId, new { PoNo = poNo, ItemId = itemId }, transaction, cancellationToken));

    private static async Task InsertLinesAsync(
        long id, IEnumerable<GoodsReceiptLine> lines, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // The '*' Location and Lot of the line's warehouse and item are the company's (StockKeys, TASK-CORE-091)
        foreach (var l in lines)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                InsertLine,
                companyId,
                new
                {
                    Id = id,
                    l.Seq,
                    l.ItemId,
                    l.ItemName,
                    l.WarehouseId,
                    l.LotId,
                    l.GrQty,
                    l.GrPrc,
                    l.GrAmt,
                    l.TaxCodeId,
                    l.SupplyAmt,
                    l.TaxAmt,
                    l.Deductible,
                    l.PurchaseOrderLineId,
                    l.PalletQty,
                    User = user,
                },
                transaction, cancellationToken));
        }
    }

    private static DynamicParameters HeaderParameters(GoodsReceiptWrite receipt, string user, object keys)
    {
        var h = receipt.Header;
        var t = receipt.Totals;
        var parameters = new DynamicParameters(new
        {
            h.VendorId,
            h.GrDt,
            h.WarehouseId,
            h.RefNo,
            h.Remarks,
            h.CurrencyCode,
            h.ExchangeRate,
            t.SupplyAmt,
            t.TaxAmt,
            t.TotGrAmt,
            t.TotBaseAmt,
            h.TaxIncluded,
            User = user,
        });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string GrNo, long VendorId, string? VendorName, DateOnly? GrDt, long WarehouseId, string? RefNo, string? Remarks,
        string CurrencyCode, decimal ExchangeRate, decimal SupplyAmt, decimal TaxAmt, decimal TotGrAmt, decimal TotBaseAmt,
        DateTime UpdatedAt, DateTime? CreatedAt, string? CreatedBy, string? UpdatedBy, bool TaxIncluded, string ConfirmStatus)
    {
        public GoodsReceiptRow ToGoodsReceiptRow() => new(
            Id, GrNo, VendorId, VendorName, GrDt, WarehouseId, RefNo, Remarks, CurrencyCode, ExchangeRate, SupplyAmt, TaxAmt, TotGrAmt,
            TotBaseAmt, Utc(UpdatedAt), Utc(CreatedAt), CreatedBy, UpdatedBy, TaxIncluded, ConfirmStatus);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

        private static DateTimeOffset? Utc(DateTime? value) => value is { } v ? Utc(v) : null;
    }
}
