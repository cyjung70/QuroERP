using System.Data;
using Dapper;
using QuroErp.Application.Mm.VendorReturns;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.SupplierInvoices;
using QuroErp.Domain.Mm.VendorReturns;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.VendorReturns;

/// <summary>
/// Vendor returns of the signed-in company (MM-UC-033). Receipts, receipt lines and supplier invoices are read in the company, so
/// another company's id is not found.
/// </summary>
internal sealed class VendorReturnRepository : IVendorReturnRepository
{
    private const string Search = """
        SELECT r.id AS vendor_return_id, r.return_no, r.return_dt, r.vendor_id, v.v_name AS vendor_name, g.gr_no, r.status,
               (SELECT s.invoice_no FROM mm_supplier_invoice s
                WHERE s.company_id = @CompanyId AND s.vendor_return_id = r.id AND s.type = 'DM'
                ORDER BY s.id LIMIT 1) AS debit_memo_no
        FROM mm_vendor_return r
        JOIN mm_goods_receipt g ON g.id = r.goods_receipt_id
        LEFT JOIN bc_vendor v ON v.id = r.vendor_id
        WHERE r.company_id = @CompanyId
          AND (@VendorId::bigint IS NULL OR r.vendor_id = @VendorId)
          AND (@FromDt::date IS NULL OR r.return_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR r.return_dt <= @ToDt)
          AND (@Status::varchar IS NULL OR r.status = @Status)
        ORDER BY r.return_dt DESC, r.return_no DESC
        LIMIT @Limit
        """;

    private const string Find = """
        SELECT r.id, r.return_no, r.goods_receipt_id, g.gr_no, r.vendor_id, v.v_name AS vendor_name, r.business_place_id, r.return_dt,
               r.status, r.void_dt, r.remarks, r.updated_at, r.created_at, r.created_by, r.updated_by
        FROM mm_vendor_return r
        JOIN mm_goods_receipt g ON g.id = r.goods_receipt_id
        LEFT JOIN bc_vendor v ON v.id = r.vendor_id
        WHERE r.company_id = @CompanyId AND r.id = @Id
        """;

    private const string Lock = "SELECT id FROM mm_vendor_return WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.goods_receipt_line_id, gl.seq AS gr_seq, l.item_id, i.item_cd, coalesce(gl.item_name, i.item_name) AS item_name,
               i.unit, l.warehouse_id, w.warehouse_code, l.location_id, loc.location_code, l.lot_id, lot.lot_no, l.return_qty, l.debit_qty,
               l.cost_prc
        FROM mm_vendor_return_line l
        JOIN mm_goods_receipt_line gl ON gl.id = l.goods_receipt_line_id
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN bc_location loc ON loc.id = l.location_id
        LEFT JOIN mm_lot lot ON lot.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.vendor_return_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectDebitMemo = """
        SELECT id, invoice_no, status, tot_amt, cls_amt, bal_amt
        FROM mm_supplier_invoice
        WHERE company_id = @CompanyId AND vendor_return_id = @Id AND type = 'DM'
        ORDER BY id LIMIT 1
        """;

    private const string LockDebitMemo = """
        SELECT id FROM mm_supplier_invoice WHERE company_id = @CompanyId AND vendor_return_id = @Id AND type = 'DM' FOR UPDATE
        """;

    // Only item receipts, as the supplier invoice reads them
    private const string LockReceipt = """
        SELECT id, gr_no, vendor_id, gr_dt, business_place_id, confirm_status
        FROM mm_goods_receipt
        WHERE company_id = @CompanyId AND id = @Id AND coalesce(type, 'ITEM') = 'ITEM'
        FOR UPDATE
        """;

    // MM-BR-785: the cost is the price of the line's GR movement that is still in force (an edit reverses and posts it again)
    private const string SelectReceiptLines = """
        SELECT gl.id, gl.goods_receipt_id, gl.seq, gl.item_id, i.item_cd, i.type AS item_type, i.lot_managed, gl.warehouse_id,
               gl.location_id, gl.lot_id, lot.lot_no, coalesce(gl.gr_qty, 0) AS gr_qty, gl.returned_qty, gl.invoiced_qty,
               (SELECT m.prc FROM mm_goods_movement m
                WHERE m.company_id = @CompanyId AND m.mov_type = @GoodsReceipt AND m.ref_key = g.gr_no AND m.ref_seq = gl.seq
                  AND m.item_id = gl.item_id AND m.parent_movement_id IS NULL
                  AND NOT EXISTS (SELECT 1 FROM mm_goods_movement x WHERE x.parent_movement_id = m.id)
                ORDER BY m.id DESC LIMIT 1) AS cost_prc
        FROM mm_goods_receipt_line gl
        JOIN mm_goods_receipt g ON g.id = gl.goods_receipt_id
        JOIN bc_item i ON i.id = gl.item_id
        LEFT JOIN mm_lot lot ON lot.id = gl.lot_id
        WHERE gl.company_id = @CompanyId AND gl.goods_receipt_id = @Id
        ORDER BY gl.seq
        """;

    private const string SelectReturnableLines = """
        SELECT gl.id AS goods_receipt_line_id, gl.seq AS gr_seq, gl.item_id, i.item_cd, coalesce(gl.item_name, i.item_name) AS item_name,
               i.unit, gl.warehouse_id, w.warehouse_code, lot.lot_no, coalesce(gl.gr_qty, 0) AS gr_qty, gl.returned_qty, gl.invoiced_qty
        FROM mm_goods_receipt_line gl
        JOIN mm_goods_receipt g ON g.id = gl.goods_receipt_id
        JOIN bc_item i ON i.id = gl.item_id
        LEFT JOIN bc_warehouse w ON w.id = gl.warehouse_id
        LEFT JOIN mm_lot lot ON lot.id = gl.lot_id
        WHERE gl.company_id = @CompanyId AND gl.goods_receipt_id = @Id AND coalesce(g.type, 'ITEM') = 'ITEM' AND i.type = 'INVENTORY'
        ORDER BY gl.seq
        """;

    private const string SelectDebitSources = """
        SELECT l.goods_receipt_line_id, s.id AS supplier_invoice_id, s.invoice_no, s.invoice_dt, s.currency_code, s.exchange_rate, l.qty,
               l.prc, l.tax_code_id, l.deductible, s.tax_included
        FROM mm_supplier_invoice_line l
        JOIN mm_supplier_invoice s ON s.id = l.supplier_invoice_id
        WHERE l.company_id = @CompanyId AND l.goods_receipt_line_id = ANY(@Ids) AND s.type = 'INV' AND l.qty > 0 AND s.confirm_status = 'CF'
        ORDER BY s.invoice_dt DESC, s.id DESC, l.seq DESC
        """;

    private const string InsertHeader = """
        INSERT INTO mm_vendor_return (company_id, return_no, goods_receipt_id, vendor_id, business_place_id, return_dt, status, remarks,
                                      created_by, updated_by)
        VALUES (@CompanyId, @ReturnNo, @GoodsReceiptId, @VendorId, @BusinessPlaceId, @ReturnDt, 'OP', @Remarks, @User, @User)
        RETURNING id
        """;

    private const string InsertLine = """
        INSERT INTO mm_vendor_return_line (company_id, vendor_return_id, seq, goods_receipt_line_id, item_id, warehouse_id, location_id,
                                           lot_id, return_qty, debit_qty, cost_prc, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @GoodsReceiptLineId, @ItemId, @WarehouseId, @LocationId, @LotId, @ReturnQty, @DebitQty, @CostPrc,
                @User, @User)
        RETURNING id
        """;

    private const string AddReceiptLineQty = """
        UPDATE mm_goods_receipt_line
        SET returned_qty = returned_qty + @Returned, invoiced_qty = invoiced_qty + @Invoiced, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string InsertMemoHeader = """
        INSERT INTO mm_supplier_invoice (company_id, invoice_no, type, vendor_id, business_place_id, ref_no, invoice_dt, due_dt, terms,
                                         currency_code, exchange_rate, supply_amt, tax_amt, tot_amt, tot_base_amt, bal_amt, status,
                                         tax_invoice_received, vendor_return_id, remarks, tax_included, created_by, updated_by)
        VALUES (@CompanyId, @InvoiceNo, 'DM', @VendorId, @BusinessPlaceId, @RefNo, @InvoiceDt, @DueDt, @Terms, @CurrencyCode, @ExchangeRate,
                @SupplyAmt, @TaxAmt, @TotAmt, @TotBaseAmt, @TotAmt, @Status, false, @VendorReturnId, @Remarks, @TaxIncluded, @User, @User)
        RETURNING id
        """;

    private const string InsertMemoLine = """
        INSERT INTO mm_supplier_invoice_line (company_id, supplier_invoice_id, seq, goods_receipt_line_id, vendor_return_line_id, item_id,
                                              qty, prc, tax_code_id, supply_amt, tax_amt, deductible, pv_amt, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @GoodsReceiptLineId, @VendorReturnLineId, @ItemId, @Qty, @Prc, @TaxCodeId, @SupplyAmt, @TaxAmt,
                @Deductible, @PvAmt, @User, @User)
        """;

    private const string Void = """
        UPDATE mm_vendor_return
        SET status = 'VO', void_dt = @VoidDt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt AND status = 'OP'
        """;

    private const string VoidMemo = """
        UPDATE mm_supplier_invoice
        SET status = 'VO', bal_amt = 0, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND type = 'DM'
        """;

    private const string SelectOpenMovements = """
        SELECT m.id FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.mov_type = @MovType AND m.ref_key = @RefKey AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    public async Task<IReadOnlyList<VendorReturnSummaryDto>> SearchAsync(
        VendorReturnSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VendorReturnSummaryDto>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                query.VendorId,
                FromDt = query.From,
                ToDt = query.To,
                Status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim().ToUpperInvariant(),
                Limit = limit,
            },
            transaction,
            cancellationToken))];

    public async Task<VendorReturnRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToVendorReturnRow();
    }

    public async Task<IReadOnlyList<VendorReturnLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<VendorReturnLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public async Task<VendorReturnDebitMemoRow?> FindDebitMemoAsync(
        long vendorReturnId, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                LockDebitMemo, companyId, new { Id = vendorReturnId }, transaction, cancellationToken));
        }
        return await transaction.Connection!.QuerySingleOrDefaultAsync<VendorReturnDebitMemoRow>(
            CompanySql.Command(SelectDebitMemo, companyId, new { Id = vendorReturnId }, transaction, cancellationToken));
    }

    public Task<ReturnGoodsReceipt?> LockGoodsReceiptAsync(
        long goodsReceiptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ReturnGoodsReceipt>(
            CompanySql.Command(LockReceipt, companyId, new { Id = goodsReceiptId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<ReturnReceiptLine>> FindReceiptLinesAsync(
        long goodsReceiptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ReturnReceiptLine>(CompanySql.Command(
            SelectReceiptLines, companyId, new { Id = goodsReceiptId, GoodsReceipt = MovementType.GoodsReceipt }, transaction,
            cancellationToken))];

    public async Task<IReadOnlyList<ReturnableLineRow>> FindReturnableLinesAsync(
        long goodsReceiptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ReturnableLineRow>(
            CompanySql.Command(SelectReturnableLines, companyId, new { Id = goodsReceiptId }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<DebitSource>> FindDebitSourcesAsync(
        IReadOnlyCollection<long> goodsReceiptLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        goodsReceiptLineIds.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<DebitSource>(CompanySql.Command(
                SelectDebitSources, companyId, new { Ids = goodsReceiptLineIds.ToArray() }, transaction, cancellationToken))];

    public async Task<(long Id, IReadOnlyDictionary<int, long> LineIds)> InsertAsync(
        string returnNo, VendorReturnWrite write, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var id = await connection.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader,
            companyId,
            new { ReturnNo = returnNo, write.GoodsReceiptId, write.VendorId, write.BusinessPlaceId, write.ReturnDt, write.Remarks, User = user },
            transaction,
            cancellationToken));
        var lineIds = new Dictionary<int, long>();
        foreach (var l in write.Lines)
        {
            lineIds[l.Seq] = await connection.ExecuteScalarAsync<long>(CompanySql.Command(
                InsertLine,
                companyId,
                new
                {
                    Id = id,
                    l.Seq,
                    l.GoodsReceiptLineId,
                    l.ItemId,
                    l.WarehouseId,
                    l.LocationId,
                    l.LotId,
                    l.ReturnQty,
                    l.DebitQty,
                    l.CostPrc,
                    User = user,
                },
                transaction,
                cancellationToken));
        }
        return (id, lineIds);
    }

    public Task AddReceiptLineQtyAsync(
        IReadOnlyDictionary<long, (decimal Returned, decimal Invoiced)> qtyByReceiptLine, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            AddReceiptLineQty, companyId,
            qtyByReceiptLine.Select(e => new { Id = e.Key, e.Value.Returned, e.Value.Invoiced, User = user }), transaction, cancellationToken));

    public async Task<long> InsertDebitMemoAsync(
        string invoiceNo, long businessPlaceId, long vendorReturnId, DebitMemo memo, IReadOnlyDictionary<int, long> returnLineIds,
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var h = memo.Header;
        var t = memo.Totals;
        var id = await connection.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertMemoHeader,
            companyId,
            new
            {
                InvoiceNo = invoiceNo,
                h.VendorId,
                BusinessPlaceId = businessPlaceId,
                h.RefNo,
                h.InvoiceDt,
                h.DueDt,
                h.Terms,
                h.CurrencyCode,
                h.ExchangeRate,
                t.SupplyAmt,
                t.TaxAmt,
                t.TotAmt,
                t.TotBaseAmt,
                Status = SupplierInvoiceRules.StatusOf(false, t.TotAmt, t.TotAmt),
                VendorReturnId = vendorReturnId,
                h.Remarks,
                h.TaxIncluded,
                User = user,
            },
            transaction,
            cancellationToken));
        foreach (var m in memo.Lines)
        {
            var l = m.Line;
            await connection.ExecuteAsync(CompanySql.Command(
                InsertMemoLine,
                companyId,
                new
                {
                    Id = id,
                    l.Seq,
                    l.GoodsReceiptLineId,
                    VendorReturnLineId = returnLineIds[m.ReturnSeq],
                    l.ItemId,
                    l.Qty,
                    l.Prc,
                    l.TaxCodeId,
                    l.SupplyAmt,
                    l.TaxAmt,
                    l.Deductible,
                    l.PvAmt,
                    User = user,
                },
                transaction,
                cancellationToken));
        }
        return id;
    }

    public async Task<bool> VoidAsync(
        long id, DateTimeOffset updatedAt, DateOnly voidDt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Void, companyId, new { Id = id, UpdatedAt = updatedAt, VoidDt = voidDt, User = user }, transaction, cancellationToken)) == 1;

    public Task VoidDebitMemoAsync(long supplierInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            VoidMemo, companyId, new { Id = supplierInvoiceId, User = user }, transaction, cancellationToken));

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string movType, string refKey, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { MovType = movType, RefKey = refKey }, transaction, cancellationToken))];

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string ReturnNo, long GoodsReceiptId, string GrNo, long VendorId, string? VendorName, long BusinessPlaceId,
        DateOnly ReturnDt, string Status, DateOnly? VoidDt, string? Remarks, DateTime UpdatedAt, DateTime? CreatedAt, string? CreatedBy,
        string? UpdatedBy)
    {
        public VendorReturnRow ToVendorReturnRow() => new(
            Id, ReturnNo, GoodsReceiptId, GrNo, VendorId, VendorName, BusinessPlaceId, ReturnDt, Status, VoidDt, Remarks, Utc(UpdatedAt),
            CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
