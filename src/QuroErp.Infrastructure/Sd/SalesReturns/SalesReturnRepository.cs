using System.Data;
using Dapper;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.SalesReturns;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Sd.SalesReturns;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Infrastructure.Mm.Inventory;

namespace QuroErp.Infrastructure.Sd.SalesReturns;

/// <summary>
/// Sales returns of the signed-in company (SD-UC-052). Shipments, shipment lines and invoices are read in the company, so another
/// company's id is not found.
/// </summary>
internal sealed class SalesReturnRepository : ISalesReturnRepository
{
    private const string Search = """
        SELECT r.id AS sales_return_id, r.return_no, r.return_dt, r.customer_id, c.c_name AS customer_name, s.ship_no, r.status,
               (SELECT d.dn_no FROM sd_sales_invoice d
                WHERE d.company_id = @CompanyId AND d.sales_return_id = r.id AND d.type = 'CM'
                ORDER BY d.id LIMIT 1) AS credit_memo_no
        FROM sd_sales_return r
        JOIN sd_shipment s ON s.id = r.shipment_id
        LEFT JOIN bc_customer c ON c.id = r.customer_id
        WHERE r.company_id = @CompanyId
          AND (@CustomerId::bigint IS NULL OR r.customer_id = @CustomerId)
          AND (@FromDt::date IS NULL OR r.return_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR r.return_dt <= @ToDt)
          AND (@Status::varchar IS NULL OR r.status = @Status)
        ORDER BY r.return_dt DESC, r.return_no DESC
        LIMIT @Limit
        """;

    private const string Find = """
        SELECT r.id, r.return_no, r.shipment_id, s.ship_no, r.customer_id, c.c_name AS customer_name, r.business_place_id, r.return_dt,
               r.status, r.void_dt, r.cm_reason01 AS r1, r.cm_reason02 AS r2, r.cm_reason03 AS r3, r.cm_reason04 AS r4, r.cm_reason05 AS r5,
               r.cm_reason06 AS r6, r.cm_reason07 AS r7, r.cm_reason08 AS r8, r.remarks, r.updated_at, r.created_at, r.created_by, r.updated_by
        FROM sd_sales_return r
        JOIN sd_shipment s ON s.id = r.shipment_id
        LEFT JOIN bc_customer c ON c.id = r.customer_id
        WHERE r.company_id = @CompanyId AND r.id = @Id
        """;

    private const string Lock = "SELECT id FROM sd_sales_return WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.shipment_line_id, sl.seq AS ship_seq, l.item_id, i.item_cd, coalesce(sl.item_name, i.item_name) AS item_name,
               i.unit, l.warehouse_id, w.warehouse_code, l.location_id, loc.location_code, l.lot_id, lot.lot_no, l.return_qty, l.unbilled_qty,
               l.credit_qty, l.cost_prc
        FROM sd_sales_return_line l
        JOIN sd_shipment_line sl ON sl.id = l.shipment_line_id
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN bc_location loc ON loc.id = l.location_id
        LEFT JOIN mm_lot lot ON lot.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.sales_return_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectCreditMemo = """
        SELECT id, dn_no, status, coalesce(tot_dn_amt, 0) AS tot_dn_amt, coalesce(bal_amt, 0) AS bal_amt
        FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND sales_return_id = @Id AND type = 'CM'
        ORDER BY id LIMIT 1
        """;

    private const string LockCreditMemo = """
        SELECT id FROM sd_sales_invoice WHERE company_id = @CompanyId AND sales_return_id = @Id AND type = 'CM' FOR UPDATE
        """;

    private const string LockShipment = """
        SELECT id, ship_no, customer_id, status, ship_dt, business_place_id, currency_code
        FROM sd_shipment
        WHERE company_id = @CompanyId AND id = @Id
        FOR UPDATE
        """;

    private const string SelectShipmentLines = """
        SELECT l.id, l.shipment_id, l.seq, l.item_id, i.item_cd, i.type AS item_type, coalesce(i.lot_managed, false) AS lot_managed,
               l.warehouse_id, l.location_id, l.lot_id, t.lot_no, l.ship_qty, l.billed_qty, l.returned_qty, l.returned_unbilled_qty
        FROM sd_shipment_line l
        JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN mm_lot t ON t.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.shipment_id = @Id
        ORDER BY l.seq
        """;

    // SD-BR-555: the issues still in force; a migrated shipment's stock was issued under its invoice number (0303)
    private const string SelectShipmentIssues = """
        SELECT m.id, m.ref_seq, m.item_id, m.set_item_id, -m.qty AS qty, m.prc, m.location_id, m.lot_id
        FROM sd_shipment s
        LEFT JOIN sd_sales_invoice d ON d.id = s.sales_invoice_id AND s.sales_invoice_id = s.id
        JOIN mm_goods_movement m ON m.company_id = s.company_id AND m.mov_type = @Delivery AND m.ref_key IN (s.ship_no, d.dn_no)
        WHERE s.company_id = @CompanyId AND s.id = @Id AND m.parent_movement_id IS NULL AND m.qty < 0
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    private const string SelectReturnableLines = """
        SELECT l.id AS shipment_line_id, l.seq AS ship_seq, l.item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit,
               l.warehouse_id, w.warehouse_code, t.lot_no, coalesce(i.lot_managed, false) AS lot_managed, l.ship_qty, l.billed_qty,
               l.returned_qty, l.returned_unbilled_qty
        FROM sd_shipment_line l
        JOIN sd_shipment s ON s.id = l.shipment_id
        JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN mm_lot t ON t.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.shipment_id = @Id AND s.status <> 'VO' AND s.confirm_status = 'CF' AND i.type <> 'SERVICE'
        ORDER BY l.seq
        """;

    // SD-BR-557: invoice lines that bill the shipment line, and the BILL_THEN_SHIP invoice line it shipped (only its shipped qty)
    private const string SelectCreditSources = """
        SELECT sl.id AS shipment_line_id, d.id AS sales_invoice_id, d.dn_no, coalesce(d.dn_dt, d.created_at::date) AS dn_dt, d.currency_code,
               d.exchange_rate,
               CASE WHEN il.id = sl.sales_invoice_line_id THEN least(coalesce(il.dn_qty, 0), sl.ship_qty) ELSE coalesce(il.dn_qty, 0) END AS qty,
               coalesce(il.dn_prc, 0) AS prc, coalesce(il.dc_rate, 0) AS dc_rate, il.tax_code_id, d.warehouse_id, d.rep,
               d.tax_included
        FROM sd_shipment_line sl
        JOIN sd_sales_invoice_line il ON il.company_id = sl.company_id AND (il.shipment_line_id = sl.id OR il.id = sl.sales_invoice_line_id)
        JOIN sd_sales_invoice d ON d.id = il.sales_invoice_id
        WHERE sl.company_id = @CompanyId AND sl.id = ANY(@Ids) AND coalesce(d.type, 'IV') = 'IV' AND coalesce(d.status, 'OP') <> 'VO'
          AND coalesce(il.dn_qty, 0) > 0
        ORDER BY coalesce(d.dn_dt, d.created_at::date) DESC, d.id DESC, il.seq DESC
        """;

    private const string SelectCreditedQty = """
        SELECT l.shipment_line_id AS key, sum(l.credit_qty) AS value
        FROM sd_sales_return_line l
        JOIN sd_sales_return r ON r.id = l.sales_return_id
        WHERE l.company_id = @CompanyId AND l.shipment_line_id = ANY(@Ids) AND r.status <> 'VO'
        GROUP BY l.shipment_line_id
        """;

    private const string InsertHeader = """
        INSERT INTO sd_sales_return (company_id, return_no, customer_id, shipment_id, business_place_id, return_dt, status, cm_reason01,
                                     cm_reason02, cm_reason03, cm_reason04, cm_reason05, cm_reason06, cm_reason07, cm_reason08, remarks,
                                     created_by, updated_by)
        VALUES (@CompanyId, @ReturnNo, @CustomerId, @ShipmentId, @BusinessPlaceId, @ReturnDt, 'OP', @R1, @R2, @R3, @R4, @R5, @R6, @R7, @R8,
                @Remarks, @User, @User)
        RETURNING id
        """;

    // A line whose stock came back to another warehouse without its own receipt (a Kit line) keeps Location '*' there
    private const string InsertLine = $"""
        {StockKeys.EnsureStarRows}
        INSERT INTO sd_sales_return_line (company_id, sales_return_id, seq, shipment_line_id, item_id, warehouse_id, location_id, lot_id,
                                          return_qty, unbilled_qty, credit_qty, cost_prc, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ShipmentLineId, @ItemId, @WarehouseId, coalesce(@LocationId::bigint, {StockKeys.StarLocationId}), @LotId,
                @ReturnQty, @UnbilledQty, @CreditQty, @CostPrc, @User, @User)
        RETURNING id
        """;

    private const string AddShipmentLineQty = """
        UPDATE sd_shipment_line
        SET returned_qty = returned_qty + @Returned, returned_unbilled_qty = returned_unbilled_qty + @ReturnedUnbilled, updated_at = now(),
            updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SetShipmentStatus = """
        UPDATE sd_shipment SET status = @Status, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND status <> 'VO' AND status <> @Status
        """;

    // SD-BR-557: the Credit Memo moves no stock; balance = total until it is applied (SD-BR-205, SD-BR-209)
    private const string InsertMemoHeader = """
        INSERT INTO sd_sales_invoice (company_id, dn_no, customer_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks, type, status, rep,
                                      currency_code, exchange_rate, supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, cm_reason01,
                                      cm_reason02, cm_reason03, cm_reason04, cm_reason05, cm_reason06, cm_reason07, cm_reason08, sales_return_id,
                                      tax_included, created_by, updated_by)
        VALUES (@CompanyId, @DnNo, @CustomerId, @DnDt, @DnDt, @DnDt, @TotDnAmt, @TotDnAmt, @Remarks, 'CM', 'OP', @Rep, @CurrencyCode,
                @ExchangeRate, @SupplyAmt, @TaxAmt, @TotBaseAmt, @WarehouseId, @BusinessPlaceId, @R1, @R2, @R3, @R4, @R5, @R6, @R7, @R8,
                @SalesReturnId, @TaxIncluded, @User, @User)
        RETURNING id
        """;

    private const string InsertMemoLine = $"""
        {StockKeys.EnsureStarRows}
        INSERT INTO sd_sales_invoice_line (company_id, sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, warehouse_id,
                                           location_id, tax_code_id, supply_amt, tax_amt, lot_id, restock, sales_return_line_id, created_by,
                                           updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @ItemName, @DnQty, @DnPrc, @DnAmt, @WarehouseId, {StockKeys.StarLocationId}, @TaxCodeId,
                @SupplyAmt, @TaxAmt, {StockKeys.StarLotId}, @Restock, @SalesReturnLineId, @User, @User)
        """;

    private const string Void = """
        UPDATE sd_sales_return
        SET status = 'VO', void_dt = @VoidDt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt AND status = 'OP'
        """;

    // As a voided shipment voids its invoice: amounts and balance 0, lines 0
    private const string VoidMemo = """
        UPDATE sd_sales_invoice_line SET dn_qty = 0, dn_amt = 0, supply_amt = 0, tax_amt = 0, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND sales_invoice_id = @Id;
        UPDATE sd_sales_invoice
        SET status = 'VO', supply_amt = 0, tax_amt = 0, tot_dn_amt = 0, bal_amt = 0, tot_base_amt = 0, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND type = 'CM';
        """;

    private const string SelectOpenMovements = """
        SELECT m.id FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.mov_type = @MovType AND m.ref_key = @RefKey AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    public async Task<IReadOnlyList<SalesReturnSummaryDto>> SearchAsync(
        SalesReturnSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesReturnSummaryDto>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                query.CustomerId,
                FromDt = query.From,
                ToDt = query.To,
                Status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim().ToUpperInvariant(),
                Limit = limit,
            },
            transaction,
            cancellationToken))];

    public async Task<SalesReturnRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToSalesReturnRow();
    }

    public async Task<IReadOnlyList<SalesReturnLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesReturnLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public async Task<SalesReturnCreditMemoRow?> FindCreditMemoAsync(
        long salesReturnId, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                LockCreditMemo, companyId, new { Id = salesReturnId }, transaction, cancellationToken));
        }
        return await transaction.Connection!.QuerySingleOrDefaultAsync<SalesReturnCreditMemoRow>(
            CompanySql.Command(SelectCreditMemo, companyId, new { Id = salesReturnId }, transaction, cancellationToken));
    }

    public Task<ReturnShipment?> LockShipmentAsync(long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ReturnShipment>(
            CompanySql.Command(LockShipment, companyId, new { Id = shipmentId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<ReturnShipmentLine>> FindShipmentLinesAsync(
        long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ReturnShipmentLine>(
            CompanySql.Command(SelectShipmentLines, companyId, new { Id = shipmentId }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<ShipmentIssue>> FindShipmentIssuesAsync(
        long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ShipmentIssue>(CompanySql.Command(
            SelectShipmentIssues, companyId, new { Id = shipmentId, Delivery = MovementType.Delivery }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<SalesReturnableLineRow>> FindReturnableLinesAsync(
        long shipmentId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesReturnableLineRow>(
            CompanySql.Command(SelectReturnableLines, companyId, new { Id = shipmentId }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<CreditSource>> FindCreditSourcesAsync(
        IReadOnlyCollection<long> shipmentLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        shipmentLineIds.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<CreditSource>(CompanySql.Command(
                SelectCreditSources, companyId, new { Ids = shipmentLineIds.ToArray() }, transaction, cancellationToken))];

    public async Task<IReadOnlyDictionary<long, decimal>> FindCreditedQtyAsync(
        IReadOnlyCollection<long> shipmentLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        shipmentLineIds.Count == 0
            ? new Dictionary<long, decimal>()
            : (await transaction.Connection!.QueryAsync<(long Key, decimal Value)>(CompanySql.Command(
                SelectCreditedQty, companyId, new { Ids = shipmentLineIds.ToArray() }, transaction, cancellationToken)))
            .ToDictionary(r => r.Key, r => r.Value);

    public async Task<(long Id, IReadOnlyDictionary<int, long> LineIds)> InsertAsync(
        string returnNo, SalesReturnWrite write, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var r = write.Reasons;
        var id = await connection.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader,
            companyId,
            new
            {
                ReturnNo = returnNo,
                write.CustomerId,
                write.ShipmentId,
                write.BusinessPlaceId,
                write.ReturnDt,
                R1 = r[0],
                R2 = r[1],
                R3 = r[2],
                R4 = r[3],
                R5 = r[4],
                R6 = r[5],
                R7 = r[6],
                R8 = r[7],
                write.Remarks,
                User = user,
            },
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
                    l.ShipmentLineId,
                    l.ItemId,
                    l.WarehouseId,
                    l.LocationId,
                    l.LotId,
                    l.ReturnQty,
                    l.UnbilledQty,
                    l.CreditQty,
                    l.CostPrc,
                    User = user,
                },
                transaction,
                cancellationToken));
        }
        return (id, lineIds);
    }

    public Task AddShipmentLineQtyAsync(
        IReadOnlyDictionary<long, (decimal Returned, decimal ReturnedUnbilled)> qtyByShipmentLine, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            AddShipmentLineQty, companyId,
            qtyByShipmentLine.Select(e => new { Id = e.Key, e.Value.Returned, e.Value.ReturnedUnbilled, User = user }), transaction,
            cancellationToken));

    public Task SetShipmentStatusAsync(
        long shipmentId, string status, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetShipmentStatus, companyId, new { Id = shipmentId, Status = status, User = user }, transaction, cancellationToken));

    public async Task<long> InsertCreditMemoAsync(
        string dnNo, long businessPlaceId, long salesReturnId, CreditMemoSave header, IReadOnlyList<SalesReturnMemoLine> lines,
        IReadOnlyDictionary<int, long> returnLineIds, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var h = header;
        var r = h.Reasons;
        var id = await connection.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertMemoHeader,
            companyId,
            new
            {
                DnNo = dnNo,
                h.CustomerId,
                h.DnDt,
                h.TotDnAmt,
                h.Remarks,
                h.Rep,
                h.CurrencyCode,
                h.ExchangeRate,
                h.SupplyAmt,
                h.TaxAmt,
                h.TotBaseAmt,
                h.WarehouseId,
                BusinessPlaceId = businessPlaceId,
                R1 = r[0],
                R2 = r[1],
                R3 = r[2],
                R4 = r[3],
                R5 = r[4],
                R6 = r[5],
                R7 = r[6],
                R8 = r[7],
                SalesReturnId = salesReturnId,
                h.TaxIncluded,
                User = user,
            },
            transaction,
            cancellationToken));
        foreach (var m in lines)
        {
            var l = m.Line;
            await connection.ExecuteAsync(CompanySql.Command(
                InsertMemoLine,
                companyId,
                new
                {
                    Id = id,
                    l.Seq,
                    l.ItemId,
                    l.ItemName,
                    l.DnQty,
                    l.DnPrc,
                    l.DnAmt,
                    m.WarehouseId,
                    l.TaxCodeId,
                    l.SupplyAmt,
                    l.TaxAmt,
                    Restock = Domain.Sd.CreditMemos.CreditMemoRules.Restock,
                    SalesReturnLineId = returnLineIds[m.ReturnSeq],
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

    public Task VoidCreditMemoAsync(long salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            VoidMemo, companyId, new { Id = salesInvoiceId, User = user }, transaction, cancellationToken));

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string returnNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { MovType = MovementType.Return, RefKey = returnNo }, transaction, cancellationToken))];

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string ReturnNo, long ShipmentId, string ShipNo, long CustomerId, string? CustomerName, long BusinessPlaceId,
        DateOnly ReturnDt, string Status, DateOnly? VoidDt, bool R1, bool R2, bool R3, bool R4, bool R5, bool R6, bool R7, bool R8,
        string? Remarks, DateTime UpdatedAt, DateTime? CreatedAt, string? CreatedBy, string? UpdatedBy)
    {
        public SalesReturnRow ToSalesReturnRow() => new(
            Id, ReturnNo, ShipmentId, ShipNo, CustomerId, CustomerName, BusinessPlaceId, ReturnDt, Status, VoidDt,
            [R1, R2, R3, R4, R5, R6, R7, R8], Remarks, Utc(UpdatedAt), CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
