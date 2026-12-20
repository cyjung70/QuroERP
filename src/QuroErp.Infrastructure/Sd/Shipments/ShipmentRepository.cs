using System.Data;
using Dapper;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Sd.Shipments;

using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Infrastructure.Mm.Inventory;
using QuroErp.Domain.Common;

namespace QuroErp.Infrastructure.Sd.Shipments;

/// <summary>
/// Shipments of the signed-in company (TASK-CORE-100), with the SHIP_AND_BILL invoice they make, the order and invoice lines they
/// ship, their Pallets and the PDA issue lookups. Ids and document numbers are looked up in the company only.
/// </summary>
internal sealed class ShipmentRepository : IShipmentRepository
{
    private const string HeaderColumns = """
        s.id, s.ship_no, s.status, s.billing_flow, s.customer_id, c.c_name AS customer_name, s.sales_order_id, o.so_no, s.ship_dt,
        s.warehouse_id, s.currency_code, s.exchange_rate, s.ship_via, s.ship_name, s.ship_addr1, s.ship_addr2, s.ship_city, s.ship_state,
        s.ship_zip_code, s.ship_country, s.ship_phone, s.remarks, s.sales_invoice_id, d.dn_no AS sales_invoice_no, s.updated_at, s.created_at,
        s.created_by, s.updated_by, coalesce(d.tax_included, o.tax_included, false) AS tax_included, s.confirm_status
        """;

    private const string HeaderFrom = """
        FROM sd_shipment s
        JOIN bc_customer c ON c.id = s.customer_id
        LEFT JOIN sd_sales_order o ON o.id = s.sales_order_id
        LEFT JOIN sd_sales_invoice d ON d.id = s.sales_invoice_id
        WHERE s.company_id = @CompanyId
        """;

    private const string Search = $"""
        SELECT {HeaderColumns}
        {HeaderFrom}
          AND (@ShipNo::varchar IS NULL OR starts_with(s.ship_no, @ShipNo))
          AND (@CustomerId::bigint IS NULL OR s.customer_id = @CustomerId)
          AND (@CustomerNamePattern::text IS NULL OR c.c_name ILIKE @CustomerNamePattern ESCAPE '\')
          AND (@Status::varchar IS NULL OR s.status = @Status)
          AND (@FromDt::date IS NULL OR s.ship_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR s.ship_dt <= @ToDt)
        ORDER BY s.ship_dt DESC, s.ship_no DESC
        LIMIT @Limit
        """;

    private const string SelectAmountLines = """
        SELECT shipment_id, seq, ship_qty, ship_prc, coalesce(dc_rate, 0) AS dc_rate, tax_code_id
        FROM sd_shipment_line
        WHERE company_id = @CompanyId AND shipment_id = ANY(@Ids)
        ORDER BY shipment_id, seq
        """;

    private const string Find = $"""
        SELECT {HeaderColumns}
        {HeaderFrom}
          AND s.id = @Id
        """;

    private const string Lock = "SELECT id FROM sd_shipment WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit, l.warehouse_id, w.warehouse_code,
               l.lot_id, t.lot_no, l.ship_qty, l.ship_prc, l.dc_cd, coalesce(l.dc_rate, 0) AS dc_rate, l.tax_code_id, l.billed_qty,
               coalesce((SELECT sum(h.onhand_qty) FROM mm_onhand h
                         WHERE h.company_id = l.company_id AND h.item_id = l.item_id AND h.warehouse_id = l.warehouse_id), 0) AS onhand_qty,
               l.sales_order_line_id, o.so_no, ol.seq AS so_seq, l.sales_invoice_line_id, d.dn_no, dl.seq AS dn_seq,
               CASE WHEN l.sales_invoice_line_id IS NOT NULL THEN coalesce(dl.dn_qty, 0) - dl.shipped_qty - dl.cancelled_qty
                    WHEN l.sales_order_line_id IS NOT NULL THEN coalesce(ol.so_qty, 0) - ol.ship_qty END AS remaining_qty,
               l.location_id, loc.location_code, l.pallet_id, p.pallet_no, i.type AS item_type, coalesce(i.show_components, true) AS show_components
        FROM sd_shipment_line l
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN mm_lot t ON t.id = l.lot_id
        LEFT JOIN bc_location loc ON loc.id = l.location_id
        LEFT JOIN mm_pallet p ON p.id = l.pallet_id
        LEFT JOIN sd_sales_order_line ol ON ol.id = l.sales_order_line_id
        LEFT JOIN sd_sales_order o ON o.id = ol.sales_order_id
        LEFT JOIN sd_sales_invoice_line dl ON dl.id = l.sales_invoice_line_id
        LEFT JOIN sd_sales_invoice d ON d.id = dl.sales_invoice_id
        WHERE l.company_id = @CompanyId AND l.shipment_id = @Id
        ORDER BY l.seq
        """;

    // Orders in id order, so two shipments of the same orders cannot deadlock
    private const string LockOrders = """
        SELECT id FROM sd_sales_order
        WHERE company_id = @CompanyId
          AND id IN (SELECT sales_order_id FROM sd_sales_order_line WHERE company_id = @CompanyId AND id = ANY(@Ids))
        ORDER BY id
        FOR UPDATE
        """;

    private const string SelectOrderLines = """
        SELECT l.id, l.sales_order_id, o.so_no, l.seq, coalesce(o.customer_id, 0) AS customer_id, o.billing_flow, o.currency_code, o.exchange_rate,
               coalesce(l.item_id, 0) AS item_id, l.item_name, coalesce(l.so_qty, 0) AS so_qty, l.ship_qty, coalesce(l.so_prc, 0) AS so_prc,
               l.dc_cd, coalesce(l.dc_rate, 0) AS dc_rate, l.tax_code_id, o.confirm_status
        FROM sd_sales_order_line l JOIN sd_sales_order o ON o.id = l.sales_order_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
        """;

    private const string LockInvoices = """
        SELECT id FROM sd_sales_invoice
        WHERE company_id = @CompanyId
          AND id IN (SELECT sales_invoice_id FROM sd_sales_invoice_line WHERE company_id = @CompanyId AND id = ANY(@Ids))
        ORDER BY id
        FOR UPDATE
        """;

    private const string SelectInvoiceLines = """
        SELECT l.id, l.sales_invoice_id, d.dn_no, l.seq, coalesce(d.customer_id, 0) AS customer_id, coalesce(d.status, 'OP') AS status,
               d.billing_flow, d.currency_code, d.exchange_rate, coalesce(l.item_id, 0) AS item_id, l.item_name, coalesce(l.dn_qty, 0) AS dn_qty,
               l.shipped_qty, l.cancelled_qty, coalesce(l.dn_prc, 0) AS dn_prc, l.dc_cd, coalesce(l.dc_rate, 0) AS dc_rate, l.tax_code_id,
               l.sales_order_line_id
        FROM sd_sales_invoice_line l JOIN sd_sales_invoice d ON d.id = l.sales_invoice_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
        """;

    private const string SelectOrderTaxIncluded = """
        SELECT tax_included FROM sd_sales_order
        WHERE company_id = @CompanyId
          AND (id = ANY(@Ids) OR id IN (SELECT sales_order_id FROM sd_sales_order_line WHERE company_id = @CompanyId AND id = ANY(@LineIds)))
        """;

    private const string SelectOrderTerms =
        "SELECT rep, terms, due_dt, freight_charge FROM sd_sales_order WHERE company_id = @CompanyId AND id = @Id";

    private const string SelectItemCodes = "SELECT id, item_cd FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids)";

    private const string SelectUsableWarehouses = "SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND id = ANY(@Ids) AND use_yn";

    private const string SelectDefaultWarehouse = """
        SELECT coalesce(
            (SELECT w.id FROM sys_app_user u JOIN bc_warehouse w ON w.id = u.default_warehouse_id
             WHERE u.company_id = @CompanyId AND u.userid = @User AND w.company_id = @CompanyId AND w.use_yn
               AND w.warehouse_type <> 'CONSIGNMENT'),
            (SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND is_default))
        """;

    private const string HasOpenReturn = """
        SELECT EXISTS (SELECT 1 FROM sd_sales_return WHERE company_id = @CompanyId AND shipment_id = @Id AND status <> 'VO')
        """;

    private const string SelectOpenMovements = """
        SELECT m.id FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.mov_type = 'DN' AND m.ref_key = ANY(@RefKeys) AND m.ref_seq = ANY(@Seqs) AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    private const string InsertHeader = """
        INSERT INTO sd_shipment (company_id, ship_no, customer_id, sales_order_id, ship_dt, warehouse_id, currency_code, exchange_rate, status, billing_flow,
                                 ship_via, ship_name, ship_addr1, ship_addr2, ship_city, ship_state, ship_zip_code, ship_country, ship_phone,
                                 remarks, business_place_id, confirm_status, created_by, updated_by)
        VALUES (@CompanyId, @ShipNo, @CustomerId, @SalesOrderId, @ShipDt, @WarehouseId, @CurrencyCode, @ExchangeRate, @Status, @BillingFlow, @ShipVia,
                @ShipName, @ShipAddr1, @ShipAddr2, @ShipCity, @ShipState, @ShipZipCode, @ShipCountry, @ShipPhone, @Remarks, @BusinessPlaceId,
                @ConfirmStatus, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE sd_shipment
        SET sales_order_id = @SalesOrderId, warehouse_id = @WarehouseId, ship_via = @ShipVia, ship_name = @ShipName, ship_addr1 = @ShipAddr1,
            ship_addr2 = @ShipAddr2, ship_city = @ShipCity, ship_state = @ShipState, ship_zip_code = @ShipZipCode, ship_country = @ShipCountry,
            ship_phone = @ShipPhone, remarks = @Remarks, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    // SD-BR-167: the SHIP_AND_BILL invoice lines of the deleted lines go first (they reference them)
    private const string DeleteInvoiceLinesOf =
        "DELETE FROM sd_sales_invoice_line WHERE company_id = @CompanyId AND shipment_line_id = ANY(@Ids)";

    private const string DeleteLines = "DELETE FROM sd_shipment_line WHERE company_id = @CompanyId AND shipment_id = @Id AND id = ANY(@Ids)";

    // Location and Lot '*' when the line names none; the stock posting then sets the key the line issued (MM-BR-713, MM-BR-355)
    private const string InsertLine = $"""
        {StockKeys.EnsureStarRows}
        INSERT INTO sd_shipment_line (company_id, shipment_id, seq, item_id, item_name, warehouse_id, location_id, ship_qty, ship_prc, dc_cd, dc_rate,
                                      billed_qty, sales_order_line_id, tax_code_id, lot_id, sales_invoice_line_id, pallet_id, created_by,
                                      updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @ItemName, @WarehouseId, coalesce(@LocationId, {StockKeys.StarLocationId}), @ShipQty, @ShipPrc, @DcCd,
                @DcRate, @BilledQty, @SalesOrderLineId, @TaxCodeId, coalesce(@LotId, {StockKeys.StarLotId}), @SalesInvoiceLineId, @PalletId,
                @User, @User)
        RETURNING id
        """;

    private const string SetLineKey = """
        UPDATE sd_shipment_line SET location_id = @LocationId, lot_id = @LotId
        WHERE company_id = @CompanyId AND shipment_id = @Id AND seq = @Seq
        """;

    private const string LockPallets = """
        SELECT id, pallet_no, item_id, lot_id, warehouse_id, location_id, qty, status
        FROM mm_pallet
        WHERE company_id = @CompanyId AND id = ANY(@Ids)
        ORDER BY id
        FOR UPDATE
        """;

    // MM-BR-913, MM-BR-916: the SHIP event takes the qty before the UPDATE (same snapshot)
    private const string ShipPallet = """
        WITH event AS (
          INSERT INTO mm_pallet_event (company_id, pallet_id, event_type, event_dt, qty, ref_key, ref_seq, created_by, updated_by)
          SELECT company_id, id, @EventType, @EventDt, -qty, @RefKey, @Seq, @User, @User FROM mm_pallet
          WHERE company_id = @CompanyId AND id = @PalletId
        )
        UPDATE mm_pallet SET qty = 0, status = 'CLOSED', updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @PalletId
        """;

    private const string ReturnPallet = """
        WITH event AS (
          INSERT INTO mm_pallet_event (company_id, pallet_id, event_type, event_dt, qty, ref_key, ref_seq, created_by, updated_by)
          SELECT company_id, id, @EventType, @EventDt, @Qty, @RefKey, @Seq, @User, @User FROM mm_pallet
          WHERE company_id = @CompanyId AND id = @PalletId
        )
        UPDATE mm_pallet SET qty = @Qty, status = 'ACTIVE', updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @PalletId
        """;

    private const string SelectPallets = """
        SELECT p.id, p.pallet_no, p.item_id, i.item_cd, i.item_name, i.unit, p.warehouse_id, w.warehouse_code, p.location_id, loc.location_code,
               p.lot_id, t.lot_no, p.qty
        FROM mm_pallet p
        JOIN bc_item i ON i.id = p.item_id
        JOIN bc_warehouse w ON w.id = p.warehouse_id
        JOIN bc_location loc ON loc.id = p.location_id
        JOIN mm_lot t ON t.id = p.lot_id
        WHERE p.company_id = @CompanyId AND p.status = 'ACTIVE' AND p.warehouse_id = @WarehouseId
          AND (@PalletNo::varchar IS NULL OR p.pallet_no LIKE @PalletNo || '%')
          AND (@ItemId::bigint IS NULL OR p.item_id = @ItemId)
        ORDER BY p.pallet_no
        LIMIT @Limit
        """;

    // SD-BR-518: the components a Kit line issued and has not taken back, with their Location and Lot
    private const string SelectKitComponents = """
        SELECT m.ref_seq AS seq, m.item_id, i.item_cd, i.item_name, i.unit, -m.qty AS qty, loc.location_code, t.lot_no
        FROM mm_goods_movement m
        JOIN bc_item i ON i.id = m.item_id
        LEFT JOIN bc_location loc ON loc.id = m.location_id
        LEFT JOIN mm_lot t ON t.id = m.lot_id
        WHERE m.company_id = @CompanyId AND m.mov_type = 'DN' AND m.ref_key = @ShipNo AND m.set_item_id IS NOT NULL AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.ref_seq, m.id
        """;

    private const string SelectBom = """
        SELECT b.parent_item_id AS set_item_id, b.child_item_id AS item_id, i.item_cd, i.item_name, i.unit, b.child_qty
        FROM sd_bom b
        JOIN bc_item i ON i.id = b.child_item_id
        WHERE b.company_id = @CompanyId AND b.parent_item_id = ANY(@Ids)
        ORDER BY b.parent_item_id, b.seq
        """;

    private const string SetStatus = """
        UPDATE sd_shipment SET status = @Status, sales_invoice_id = @SalesInvoiceId, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string VoidHeader = """
        UPDATE sd_shipment SET status = 'VO', updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    // Lines go with the header (ON DELETE CASCADE); only a draft is deleted, and it has no invoice, return or movement
    private const string DeleteDraft =
        "DELETE FROM sd_shipment WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt AND confirm_status = 'DR'";

    private const string VoidLines = """
        UPDATE sd_shipment_line SET billed_qty = 0, updated_at = now(), updated_by = @User WHERE company_id = @CompanyId AND shipment_id = @Id
        """;

    private const string DetachInvoiceLines = """
        UPDATE sd_sales_invoice_line SET shipment_line_id = NULL, sales_order_line_id = NULL, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND sales_invoice_id = @SalesInvoiceId
        """;

    private const string DetachInvoiceHeader = """
        UPDATE sd_shipment SET status = 'OP', sales_invoice_id = NULL, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND sales_invoice_id = @SalesInvoiceId
        """;

    private const string AddOrderShipQty = """
        UPDATE sd_sales_order_line SET ship_qty = ship_qty + @Qty, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string AddOrderDnQty = """
        UPDATE sd_sales_order_line SET dn_qty = coalesce(dn_qty, 0) + @Qty, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string AddInvoiceShippedQty = """
        UPDATE sd_sales_invoice_line SET shipped_qty = shipped_qty + @Qty, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SelectOrderQuantities = """
        SELECT l.sales_order_id, coalesce(o.status, 'SO') AS status, coalesce(l.so_qty, 0) AS so_qty, l.ship_qty
        FROM sd_sales_order_line l JOIN sd_sales_order o ON o.id = l.sales_order_id
        WHERE l.company_id = @CompanyId AND l.sales_order_id = ANY(@Ids)
        """;

    private const string SetOrderStatus =
        "UPDATE sd_sales_order SET status = @Status, updated_at = now(), updated_by = @User WHERE company_id = @CompanyId AND id = @Id";

    private const string LockInvoice = "SELECT id FROM sd_sales_invoice WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectInvoice = """
        SELECT id, dn_no, coalesce(tot_dn_amt, 0) AS tot_dn_amt, coalesce(bal_amt, 0) AS bal_amt, status FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string InsertInvoice = """
        INSERT INTO sd_sales_invoice (company_id, dn_no, customer_id, sales_order_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks,
                                      terms, type, rep, ship_via, freight_charge, ship_name, ship_addr1, ship_addr2, ship_city, ship_state,
                                      ship_zip_code, ship_country, ship_phone, status, currency_code, exchange_rate, supply_amt, tax_amt, tot_base_amt,
                                      warehouse_id, business_place_id, billing_flow, tax_included, tax_exemption_cert_no, created_by, updated_by)
        VALUES (@CompanyId, @DnNo, @CustomerId, @SalesOrderId, @DnDt, @DnDt, @DueDt, 0, 0, @Remarks, @Terms, @Type, @Rep, @ShipVia, @FreightCharge,
                @ShipName, @ShipAddr1, @ShipAddr2, @ShipCity, @ShipState, @ShipZipCode, @ShipCountry, @ShipPhone, 'OP', @CurrencyCode,
                @ExchangeRate, 0, 0, 0, @WarehouseId, @BusinessPlaceId, 'SHIP_AND_BILL', @TaxIncluded, @TaxExemptionCertNo, @User, @User)
        RETURNING id
        """;

    // The invoice moves no stock: Location and Lot '*'
    private const string InsertInvoiceLine = $"""
        {StockKeys.EnsureStarRows}
        INSERT INTO sd_sales_invoice_line (company_id, sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, sales_order_line_id,
                                           dc_cd, dc_rate, warehouse_id, location_id, lot_id, tax_code_id, supply_amt, tax_amt, shipment_line_id,
                                           created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @ItemName, @DnQty, @DnPrc, @DnAmt, @SalesOrderLineId, @DcCd, @DcRate, @WarehouseId, {StockKeys.StarLocationId},
                {StockKeys.StarLotId}, @TaxCodeId, @SupplyAmt, @TaxAmt, @ShipmentLineId, @User, @User)
        """;

    private const string SelectInvoiceLineInputs = """
        SELECT seq, coalesce(dn_qty, 0) AS qty, coalesce(dn_prc, 0) AS prc, coalesce(dc_rate, 0) AS dc_rate, tax_code_id
        FROM sd_sales_invoice_line
        WHERE company_id = @CompanyId AND sales_invoice_id = @Id
        ORDER BY seq
        """;

    private const string UpdateInvoiceLineAmounts = """
        UPDATE sd_sales_invoice_line SET dn_amt = @DnAmt, supply_amt = @SupplyAmt, tax_amt = @TaxAmt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND sales_invoice_id = @Id AND seq = @Seq
        """;

    private const string UpdateInvoiceHeader = """
        UPDATE sd_sales_invoice
        SET due_dt = @DueDt, terms = @Terms, rep = @Rep, ship_via = @ShipVia, freight_charge = @FreightCharge, ship_name = @ShipName,
            ship_addr1 = @ShipAddr1, ship_addr2 = @ShipAddr2, ship_city = @ShipCity, ship_state = @ShipState, ship_zip_code = @ShipZipCode,
            ship_country = @ShipCountry, ship_phone = @ShipPhone, remarks = @Remarks, warehouse_id = @WarehouseId, sales_order_id = @SalesOrderId,
            supply_amt = @SupplyAmt, tax_amt = @TaxAmt, tot_dn_amt = @TotDnAmt, bal_amt = @TotDnAmt, tot_base_amt = @TotBaseAmt, status = 'OP',
            tax_exemption_cert_no = coalesce(@TaxExemptionCertNo, tax_exemption_cert_no), updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string VoidInvoiceLines = """
        UPDATE sd_sales_invoice_line SET dn_qty = 0, dn_amt = 0, supply_amt = 0, tax_amt = 0, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND sales_invoice_id = @Id
        """;

    private const string VoidInvoiceHeader = """
        UPDATE sd_sales_invoice
        SET status = 'VO', supply_amt = 0, tax_amt = 0, tot_dn_amt = 0, bal_amt = 0, tot_base_amt = 0, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SelectOpenOrderLines = """
        SELECT o.id AS sales_order_id, o.so_no, coalesce(o.so_dt, o.created_at::date) AS so_dt, o.currency_code, o.exchange_rate, o.billing_flow,
               o.rep, o.ship_via, o.ship_name, o.ship_addr1, o.ship_addr2, o.ship_city, o.ship_state, o.ship_zip_code, o.ship_country, o.ship_phone,
               l.id AS sales_order_line_id, l.seq, l.item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit,
               coalesce(l.so_qty, 0) AS so_qty, l.ship_qty, coalesce(l.so_prc, 0) AS so_prc, l.dc_cd, coalesce(l.dc_rate, 0) AS dc_rate,
               l.tax_code_id, o.customer_id, c.c_name AS customer_name, coalesce(i.lot_managed, false) AS lot_managed,
               coalesce(i.location_managed, false) AS location_managed
        FROM sd_sales_order o
        JOIN sd_sales_order_line l ON l.sales_order_id = o.id
        JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_customer c ON c.id = o.customer_id
        WHERE o.company_id = @CompanyId
          AND (@CustomerId::bigint IS NULL OR o.customer_id = @CustomerId) AND (@SoNo::varchar IS NULL OR o.so_no = @SoNo)
          AND coalesce(o.status, 'SO') <> 'CL' AND o.billing_flow <> 'BILL_THEN_SHIP' AND o.confirm_status = 'CF'
          AND coalesce(l.so_qty, 0) - l.ship_qty > 0
        ORDER BY o.so_dt NULLS LAST, o.so_no, l.seq
        """;

    private const string SelectPdaOrder = """
        SELECT o.customer_id, o.status, o.billing_flow,
               EXISTS (SELECT 1 FROM sd_sales_order_line l
                       WHERE l.company_id = o.company_id AND l.sales_order_id = o.id AND coalesce(l.so_qty, 0) - l.ship_qty > 0) AS has_open_line,
               (SELECT i.item_cd FROM bc_item i WHERE i.company_id = o.company_id AND i.id = @ItemId) AS item_cd
        FROM sd_sales_order o
        WHERE o.company_id = @CompanyId AND o.so_no = @SoNo AND o.confirm_status = 'CF'
        """;

    private const string SelectPdaInvoice = """
        SELECT d.customer_id, d.status, d.billing_flow,
               EXISTS (SELECT 1 FROM sd_sales_invoice_line l
                       WHERE l.company_id = d.company_id AND l.sales_invoice_id = d.id
                         AND coalesce(l.dn_qty, 0) - l.shipped_qty - l.cancelled_qty > 0) AS has_open_line,
               (SELECT i.item_cd FROM bc_item i WHERE i.company_id = d.company_id AND i.id = @ItemId) AS item_cd
        FROM sd_sales_invoice d
        WHERE d.company_id = @CompanyId AND d.dn_no = @DnNo AND coalesce(d.type, 'IV') = 'IV'
        """;

    private const string SelectUnbilledLines = """
        SELECT s.id AS shipment_id, s.ship_no, s.ship_dt, l.id AS shipment_line_id, l.seq, l.item_id, i.item_cd,
               coalesce(l.item_name, i.item_name) AS item_name, l.warehouse_id, l.ship_qty, l.billed_qty, l.ship_qty - l.billed_qty - l.returned_unbilled_qty AS unbilled_qty,
               l.ship_prc, l.dc_cd, coalesce(l.dc_rate, 0) AS dc_rate, l.tax_code_id, ol.sales_order_id, o.so_no
        FROM sd_shipment s
        JOIN sd_shipment_line l ON l.shipment_id = s.id
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN sd_sales_order_line ol ON ol.id = l.sales_order_line_id
        LEFT JOIN sd_sales_order o ON o.id = ol.sales_order_id
        WHERE s.company_id = @CompanyId AND s.customer_id = @CustomerId AND s.currency_code = @CurrencyCode AND s.billing_flow = 'SHIP_THEN_BILL' AND s.status <> 'VO'
          AND s.confirm_status = 'CF' AND l.ship_qty - l.billed_qty - l.returned_unbilled_qty > 0
        ORDER BY s.ship_dt, s.ship_no, l.seq
        """;

    private const string SelectUnshippedInvoiceLines = """
        SELECT l.id AS sales_invoice_line_id, d.id AS sales_invoice_id, d.dn_no, l.seq, l.item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name,
               coalesce(l.dn_qty, 0) AS invoiced_qty, l.shipped_qty, l.cancelled_qty,
               coalesce(l.dn_qty, 0) - l.shipped_qty - l.cancelled_qty AS unshipped_qty, coalesce(l.dn_prc, 0) AS prc, l.dc_cd,
               coalesce(l.dc_rate, 0) AS dc_rate, l.tax_code_id, d.currency_code, d.exchange_rate, i.unit,
               coalesce(i.lot_managed, false) AS lot_managed, coalesce(i.location_managed, false) AS location_managed, d.customer_id,
               c.c_name AS customer_name
        FROM sd_sales_invoice d
        JOIN sd_sales_invoice_line l ON l.sales_invoice_id = d.id
        JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_customer c ON c.id = d.customer_id
        WHERE d.company_id = @CompanyId
          AND (@CustomerId::bigint IS NULL OR d.customer_id = @CustomerId) AND (@DnNo::varchar IS NULL OR d.dn_no = @DnNo)
          AND d.billing_flow = 'BILL_THEN_SHIP' AND coalesce(d.status, 'OP') <> 'VO'
          AND coalesce(l.dn_qty, 0) - l.shipped_qty - l.cancelled_qty > 0
        ORDER BY d.dn_dt NULLS LAST, d.dn_no, l.seq
        """;

    private const string SelectPrintLines = """
        SELECT l.seq, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit, w.warehouse_code, t.lot_no, l.ship_qty,
               loc.location_code
        FROM sd_shipment_line l
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN mm_lot t ON t.id = l.lot_id
        LEFT JOIN bc_location loc ON loc.id = l.location_id
        WHERE l.company_id = @CompanyId AND l.shipment_id = @Id
        ORDER BY l.seq
        """;

    private const string InvoiceType = "IV";

    public async Task<IReadOnlyList<ShipmentRow>> SearchAsync(
        ShipmentSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<Row>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                ShipNo = string.IsNullOrWhiteSpace(query.ShipNo) ? null : query.ShipNo.Trim().ToUpperInvariant(),
                query.CustomerId,
                CustomerNamePattern = string.IsNullOrWhiteSpace(query.CustomerName) ? null : "%" + EscapeLike(query.CustomerName.Trim()) + "%",
                Status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status,
                query.FromDt,
                query.ToDt,
                Limit = limit,
            },
            transaction,
            cancellationToken))).Select(r => r.ToShipmentRow())];

    public async Task<IReadOnlyList<ShipmentAmountLineRow>> FindAmountLinesAsync(
        IReadOnlyList<long> shipmentIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentAmountLineRow>(CompanySql.Command(
            SelectAmountLines, companyId, new { Ids = shipmentIds.ToArray() }, transaction, cancellationToken))).AsList();

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    public async Task<ShipmentRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToShipmentRow();
    }

    public async Task<IReadOnlyList<ShipmentLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<ShipmentOrderLine>> LockOrderLinesAsync(
        IReadOnlyCollection<long> salesOrderLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parameters = new { Ids = salesOrderLineIds.ToArray() };
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(LockOrders, companyId, parameters, transaction, cancellationToken));
        return (await transaction.Connection!.QueryAsync<ShipmentOrderLine>(
            CompanySql.Command(SelectOrderLines, companyId, parameters, transaction, cancellationToken))).AsList();
    }

    public async Task<IReadOnlyList<ShipmentInvoiceLine>> LockInvoiceLinesAsync(
        IReadOnlyCollection<long> salesInvoiceLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parameters = new { Ids = salesInvoiceLineIds.ToArray() };
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(LockInvoices, companyId, parameters, transaction, cancellationToken));
        return (await transaction.Connection!.QueryAsync<ShipmentInvoiceLine>(
            CompanySql.Command(SelectInvoiceLines, companyId, parameters, transaction, cancellationToken))).AsList();
    }

    public Task<ShipmentOrderTerms?> FindOrderTermsAsync(
        long salesOrderId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ShipmentOrderTerms?>(
            CompanySql.Command(SelectOrderTerms, companyId, new { Id = salesOrderId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<bool>> FindOrderTaxIncludedAsync(
        IReadOnlyCollection<long> salesOrderIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken,
        IReadOnlyCollection<long>? salesOrderLineIds = null) =>
        salesOrderIds.Count == 0 && (salesOrderLineIds?.Count ?? 0) == 0
            ? []
            : (await transaction.Connection!.QueryAsync<bool>(CompanySql.Command(
                SelectOrderTaxIncluded, companyId, new { Ids = salesOrderIds.ToArray(), LineIds = salesOrderLineIds?.ToArray() ?? [] },
                transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyDictionary<long, string>> FindItemCodesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string ItemCd)>(CompanySql.Command(
            SelectItemCodes, companyId, new { Ids = itemIds.ToArray() }, transaction, cancellationToken)))
        .ToDictionary(r => r.Id, r => r.ItemCd);

    public async Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectUsableWarehouses, companyId, new { Ids = warehouseIds.ToArray() }, transaction, cancellationToken))).ToHashSet();

    public Task<long?> FindDefaultWarehouseAsync(
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<long?>(
            CompanySql.Command(SelectDefaultWarehouse, companyId, new { User = user }, transaction, cancellationToken));

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        IReadOnlyCollection<string> refKeys, IReadOnlyCollection<int> seqs,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { RefKeys = refKeys.ToArray(), Seqs = seqs.ToArray() },
            transaction, cancellationToken))).AsList();

    public Task<bool> HasOpenReturnAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(CompanySql.Command(HasOpenReturn, companyId, new { Id = id }, transaction, cancellationToken));

    public async Task<(long Id, IReadOnlyDictionary<int, long> LineIds)> InsertAsync(
        string shipNo, long businessPlaceId, ShipmentHeader header, string status, IReadOnlyList<ShipmentLine> lines, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken, string confirmStatus = DocumentConfirmStatus.Confirmed)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId,
            HeaderParameters(header, user, new { ShipNo = shipNo, BusinessPlaceId = businessPlaceId, Status = status, ConfirmStatus = confirmStatus }),
            transaction, cancellationToken));
        return (id, await InsertLinesAsync(id, lines, user, companyId, transaction, cancellationToken));
    }

    public async Task<bool> DeleteDraftAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            DeleteDraft, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) > 0;

    public async Task<IReadOnlyDictionary<int, long>?> UpdateAsync(
        long id, ShipmentHeader header, IReadOnlyCollection<long> deletedLineIds, IReadOnlyList<ShipmentLine> added, DateTimeOffset updatedAt,
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                UpdateHeader, companyId, HeaderParameters(header, user, new { Id = id, UpdatedAt = updatedAt }),
                transaction, cancellationToken)) == 0)
        {
            return null;
        }
        if (deletedLineIds.Count > 0)
        {
            var ids = new { Id = id, Ids = deletedLineIds.ToArray() };
            await connection.ExecuteAsync(CompanySql.Command(DeleteInvoiceLinesOf, companyId, ids, transaction, cancellationToken));
            await connection.ExecuteAsync(CompanySql.Command(DeleteLines, companyId, ids, transaction, cancellationToken));
        }
        return await InsertLinesAsync(id, added, user, companyId, transaction, cancellationToken);
    }

    public async Task SetLineKeysAsync(
        long id, IReadOnlyDictionary<int, (long LocationId, long LotId)> keyBySeq,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var (seq, (locationId, lotId)) in keyBySeq.OrderBy(k => k.Key))
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                SetLineKey, companyId, new { Id = id, Seq = seq, LocationId = locationId, LotId = lotId }, transaction, cancellationToken));
        }
    }

    public async Task<IReadOnlyList<ShipmentPallet>> LockPalletsAsync(
        IReadOnlyCollection<long> palletIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentPallet>(CompanySql.Command(
            LockPallets, companyId, new { Ids = palletIds.ToArray() }, transaction, cancellationToken))).AsList();

    public Task ShipPalletsAsync(
        IReadOnlyList<ShipmentPalletShip> pallets, DateOnly eventDt, string refKey, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        PalletEventsAsync(ShipPallet, pallets, eventDt, refKey, user, companyId, transaction, cancellationToken);

    public Task ReturnPalletsAsync(
        IReadOnlyList<ShipmentPalletShip> pallets, DateOnly eventDt, string refKey, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        PalletEventsAsync(ReturnPallet, pallets, eventDt, refKey, user, companyId, transaction, cancellationToken);

    // Pallet rows in id order, as the lock takes them
    private static async Task PalletEventsAsync(
        string sql, IReadOnlyList<ShipmentPalletShip> pallets, DateOnly eventDt, string refKey, string user,
        long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var p in pallets.OrderBy(p => p.PalletId))
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                sql,
                companyId,
                new { p.PalletId, p.Seq, p.Qty, EventType = PalletRules.ShipEvent, EventDt = eventDt, RefKey = refKey, User = user },
                transaction,
                cancellationToken));
        }
    }

    public async Task<IReadOnlyList<ShipmentPalletDto>> FindPalletsAsync(
        ShipmentPalletQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentPalletDto>(CompanySql.Command(
            SelectPallets,
            companyId,
            new { query.WarehouseId, PalletNo = query.PalletNo is null ? null : EscapeLike(query.PalletNo), query.ItemId, Limit = limit },
            transaction,
            cancellationToken))).AsList();

    public async Task<IReadOnlyList<ShipmentKitComponentRow>> FindKitComponentsAsync(
        string shipNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentKitComponentRow>(CompanySql.Command(
            SelectKitComponents, companyId, new { ShipNo = shipNo }, transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<ShipmentBomRow>> FindBomAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentBomRow>(CompanySql.Command(
            SelectBom, companyId, new { Ids = itemIds.ToArray() }, transaction, cancellationToken))).AsList();

    public Task SetStatusAsync(
        long id, string status, long? salesInvoiceId, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetStatus, companyId, new { Id = id, Status = status, SalesInvoiceId = salesInvoiceId, User = user },
            transaction, cancellationToken));

    public async Task<bool> VoidAsync(
        long id, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                VoidHeader, companyId, new { Id = id, UpdatedAt = updatedAt, User = user }, transaction, cancellationToken)) == 0)
        {
            return false;
        }
        await connection.ExecuteAsync(CompanySql.Command(
            VoidLines, companyId, new { Id = id, User = user }, transaction, cancellationToken));
        return true;
    }

    public Task AddOrderShipQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByOrderLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        AddQtyAsync(AddOrderShipQty, qtyByOrderLine, user, companyId, transaction, cancellationToken);

    public Task AddOrderDnQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByOrderLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        AddQtyAsync(AddOrderDnQty, qtyByOrderLine, user, companyId, transaction, cancellationToken);

    public Task AddInvoiceShippedQtyAsync(
        IReadOnlyDictionary<long, decimal> qtyByInvoiceLine, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        AddQtyAsync(AddInvoiceShippedQty, qtyByInvoiceLine, user, companyId, transaction, cancellationToken);

    public async Task<IReadOnlyList<ShipmentOrderQuantity>> FindOrderQuantitiesAsync(
        IReadOnlyCollection<long> salesOrderIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentOrderQuantity>(CompanySql.Command(
            SelectOrderQuantities, companyId, new { Ids = salesOrderIds.ToArray() }, transaction, cancellationToken))).AsList();

    public Task SetOrderStatusAsync(
        long salesOrderId, string status, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetOrderStatus, companyId, new { Id = salesOrderId, Status = status, User = user }, transaction, cancellationToken));

    public async Task<ShipmentInvoiceRow?> FindInvoiceAsync(
        long salesInvoiceId, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(
                CompanySql.Command(LockInvoice, companyId, new { Id = salesInvoiceId }, transaction, cancellationToken));
        }
        return await transaction.Connection!.QuerySingleOrDefaultAsync<ShipmentInvoiceRow>(
            CompanySql.Command(SelectInvoice, companyId, new { Id = salesInvoiceId }, transaction, cancellationToken));
    }

    public Task<long> InsertInvoiceAsync(
        string dnNo, long businessPlaceId, ShipmentInvoiceHeader header, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertInvoice, companyId, InvoiceParameters(header, user, new { DnNo = dnNo, BusinessPlaceId = businessPlaceId, Type = InvoiceType }),
            transaction, cancellationToken));

    public async Task<IReadOnlyList<ShipmentInvoiceInput>> FindInvoiceLineInputsAsync(
        long salesInvoiceId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ShipmentInvoiceInput>(CompanySql.Command(
            SelectInvoiceLineInputs, companyId, new { Id = salesInvoiceId }, transaction, cancellationToken))).AsList();

    public async Task UpdateInvoiceAsync(
        long salesInvoiceId, ShipmentInvoiceHeader header, IReadOnlyList<ShipmentInvoiceLineWrite> added,
        IReadOnlyList<ShipmentInvoiceLineAmounts> amounts, ShipmentInvoiceTotals totals, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        foreach (var l in added)
        {
            await connection.ExecuteAsync(CompanySql.Command(
                InsertInvoiceLine,
                companyId,
                new
                {
                    Id = salesInvoiceId,
                    l.Seq,
                    l.ItemId,
                    l.ItemName,
                    l.DnQty,
                    l.DnPrc,
                    l.DnAmt,
                    l.SalesOrderLineId,
                    l.DcCd,
                    l.DcRate,
                    l.WarehouseId,
                    l.TaxCodeId,
                    l.SupplyAmt,
                    l.TaxAmt,
                    l.ShipmentLineId,
                    User = user,
                },
                transaction, cancellationToken));
        }
        foreach (var a in amounts)
        {
            await connection.ExecuteAsync(CompanySql.Command(
                UpdateInvoiceLineAmounts, companyId, new { Id = salesInvoiceId, a.Seq, a.DnAmt, a.SupplyAmt, a.TaxAmt, User = user },
                transaction, cancellationToken));
        }
        await connection.ExecuteAsync(CompanySql.Command(
            UpdateInvoiceHeader,
            companyId,
            InvoiceParameters(header, user, new { Id = salesInvoiceId, totals.SupplyAmt, totals.TaxAmt, totals.TotDnAmt, totals.TotBaseAmt }),
            transaction,
            cancellationToken));
    }

    public async Task DetachInvoiceAsync(
        long id, long salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        var parameters = new { Id = id, SalesInvoiceId = salesInvoiceId, User = user };
        await connection.ExecuteAsync(CompanySql.Command(DetachInvoiceLines, companyId, parameters, transaction, cancellationToken));
        await connection.ExecuteAsync(CompanySql.Command(VoidLines, companyId, parameters, transaction, cancellationToken));
        await connection.ExecuteAsync(CompanySql.Command(DetachInvoiceHeader, companyId, parameters, transaction, cancellationToken));
    }

    public async Task VoidInvoiceAsync(
        long salesInvoiceId, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parameters = new { Id = salesInvoiceId, User = user };
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            VoidInvoiceLines, companyId, parameters, transaction, cancellationToken));
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            VoidInvoiceHeader, companyId, parameters, transaction, cancellationToken));
    }

    public async Task<IReadOnlyList<OpenOrderLineRow>> FindOpenOrderLinesAsync(
        long? customerId, string? soNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<OpenOrderLineRow>(CompanySql.Command(
            SelectOpenOrderLines, companyId, new { CustomerId = customerId, SoNo = soNo }, transaction, cancellationToken))).AsList();

    public Task<PdaDocumentRow?> FindPdaOrderAsync(
        string soNo, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<PdaDocumentRow?>(CompanySql.Command(
            SelectPdaOrder, companyId, new { SoNo = soNo, ItemId = itemId }, transaction, cancellationToken));

    public Task<PdaDocumentRow?> FindPdaInvoiceAsync(
        string dnNo, long? itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<PdaDocumentRow?>(CompanySql.Command(
            SelectPdaInvoice, companyId, new { DnNo = dnNo, ItemId = itemId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<UnbilledShipmentLineDto>> FindUnbilledLinesAsync(
        long customerId, string currencyCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<UnbilledShipmentLineDto>(CompanySql.Command(
            SelectUnbilledLines, companyId, new { CustomerId = customerId, CurrencyCode = currencyCode },
            transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<UnshippedInvoiceLineDto>> FindUnshippedInvoiceLinesAsync(
        long? customerId, string? dnNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<UnshippedInvoiceLineDto>(CompanySql.Command(
            SelectUnshippedInvoiceLines, companyId, new { CustomerId = customerId, DnNo = dnNo },
            transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<ShipmentPrintLine>> FindPrintLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<PrintRow>(
                CompanySql.Command(SelectPrintLines, companyId, new { Id = id }, transaction, cancellationToken)))
            .Select(r => new ShipmentPrintLine(r.Seq, r.ItemCd, r.ItemName, r.Unit, r.WarehouseCode, r.LotNo, r.ShipQty, r.LocationCode))];

    private static async Task<IReadOnlyDictionary<int, long>> InsertLinesAsync(
        long id, IReadOnlyList<ShipmentLine> lines, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // The '*' Location and Lot of the line's warehouse and item are the company's (StockKeys, TASK-CORE-091)
        var ids = new Dictionary<int, long>(lines.Count);
        foreach (var l in lines)
        {
            ids[l.Seq] = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
                InsertLine,
                companyId,
                new
                {
                    Id = id,
                    l.Seq,
                    l.ItemId,
                    l.ItemName,
                    l.WarehouseId,
                    l.ShipQty,
                    l.ShipPrc,
                    l.DcCd,
                    l.DcRate,
                    l.BilledQty,
                    l.SalesOrderLineId,
                    l.TaxCodeId,
                    l.LotId,
                    l.SalesInvoiceLineId,
                    l.LocationId,
                    l.PalletId,
                    User = user,
                },
                transaction, cancellationToken));
        }
        return ids;
    }

    private static async Task AddQtyAsync(
        string sql, IReadOnlyDictionary<long, decimal> qtyById, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // Rows in id order, as the other documents touching them
        foreach (var (id, qty) in qtyById.OrderBy(q => q.Key))
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                sql, companyId, new { Id = id, Qty = qty, User = user }, transaction, cancellationToken));
        }
    }

    private static DynamicParameters HeaderParameters(ShipmentHeader h, string user, object keys)
    {
        var s = h.ShipTo;
        var parameters = new DynamicParameters(new
        {
            h.CustomerId,
            h.SalesOrderId,
            h.ShipDt,
            h.WarehouseId,
            h.CurrencyCode,
            h.ExchangeRate,
            h.BillingFlow,
            h.ShipVia,
            s.ShipName,
            s.ShipAddr1,
            s.ShipAddr2,
            s.ShipCity,
            s.ShipState,
            s.ShipZipCode,
            s.ShipCountry,
            s.ShipPhone,
            h.Remarks,
            User = user,
        });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    private static DynamicParameters InvoiceParameters(ShipmentInvoiceHeader h, string user, object keys)
    {
        var s = h.ShipTo;
        var parameters = new DynamicParameters(new
        {
            h.CustomerId,
            h.SalesOrderId,
            h.DnDt,
            h.DueDt,
            h.Terms,
            h.Rep,
            h.ShipVia,
            h.FreightCharge,
            s.ShipName,
            s.ShipAddr1,
            s.ShipAddr2,
            s.ShipCity,
            s.ShipState,
            s.ShipZipCode,
            s.ShipCountry,
            s.ShipPhone,
            h.CurrencyCode,
            h.ExchangeRate,
            h.WarehouseId,
            h.Remarks,
            h.TaxIncluded,
            h.TaxExemptionCertNo,
            User = user,
        });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    private sealed record PrintRow(
        int Seq, string? ItemCd, string? ItemName, string? Unit, string? WarehouseCode, string? LotNo, decimal ShipQty, string? LocationCode);

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string ShipNo, string Status, string BillingFlow, long CustomerId, string? CustomerName, long? SalesOrderId, string? SoNo,
        DateOnly ShipDt, long WarehouseId, string CurrencyCode, decimal ExchangeRate, string? ShipVia, string? ShipName, string? ShipAddr1,
        string? ShipAddr2, string? ShipCity, string? ShipState, string? ShipZipCode, string? ShipCountry, string? ShipPhone, string? Remarks,
        long? SalesInvoiceId, string? SalesInvoiceNo, DateTime UpdatedAt, DateTime? CreatedAt, string? CreatedBy, string? UpdatedBy,
        bool TaxIncluded, string ConfirmStatus)
    {
        public ShipmentRow ToShipmentRow() => new(
            Id, ShipNo, Status, BillingFlow, CustomerId, CustomerName, SalesOrderId, SoNo, ShipDt, WarehouseId, CurrencyCode, ExchangeRate, ShipVia,
            new ShipmentShipTo(ShipName, ShipAddr1, ShipAddr2, ShipCity, ShipState, ShipZipCode, ShipCountry, ShipPhone), Remarks, SalesInvoiceId,
            SalesInvoiceNo, Utc(UpdatedAt), CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy, TaxIncluded, ConfirmStatus);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
