using DbUp.Engine.Output;
using FluentAssertions;
using Npgsql;
using QuroErp.Tests.Common;

namespace QuroERP.Database.Tests;

/// <summary>The demo scripts (--demo) apply on top of the migrations in a schema of their own (real PostgreSQL).</summary>
public sealed class DemoScriptTests : IDisposable
{
    private readonly string _schema = $"t_{Guid.NewGuid():N}";
    private readonly string _connectionString = "";

    public DemoScriptTests()
    {
        if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
        {
            return;
        }
        _connectionString = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { SearchPath = _schema }.ToString();
        Execute(TestDatabase.ConnectionString, $"CREATE SCHEMA {_schema}");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11")]
    public void UpgradeWithDemo_AppliesTheDemoScripts_WithThePurchaseOrderItemsVendorPriceAndLotItem()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, "SELECT count(*) FROM bc_item WHERE item_cd LIKE 'DEMO-%' AND NOT lot_managed AND usd_prc > 0").Should().Be(3);
        Scalar(connection, "SELECT count(*) FROM bc_item WHERE item_cd LIKE 'DEMO-%' AND type = 'SERVICE'").Should().Be(1);
        Scalar(connection, """
            SELECT count(*) FROM bc_purchase_price p JOIN bc_vendor v ON v.vendor_price = p.vendor_price
            JOIN bc_item i ON i.id = p.item_id
            WHERE v.v_name = 'MAPLE LEAF SUPPLY' AND i.item_cd = 'DEMO-BOLT-10' AND p.purchase_prc <> i.usd_prc
            """).Should().Be(1);
        Scalar(connection, """
            SELECT count(*) FROM bc_item
            WHERE item_cd = 'DEMO-RESIN-LOT' AND type = 'INVENTORY' AND lot_managed AND lot_managed_from IS NOT NULL
            """).Should().Be(1, "the goods receipt screen shows the lot column for it");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11")]
    public void UpgradeWithDemo_PostsTheShipmentStock_InTheDefaultWarehouse_WithTheLotBalances()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM (SELECT o.item_id, sum(o.onhand_qty) AS qty FROM mm_onhand o
                                  JOIN bc_warehouse w ON w.id = o.warehouse_id AND w.is_default GROUP BY o.item_id) o
            JOIN bc_item i ON i.id = o.item_id
            WHERE (i.item_cd, o.qty) IN (('DEMO-BOLT-10', 1060), ('DEMO-PANEL-01', 42), ('DEMO-CABLE-LOT', 50))
              AND i.onhand_qty = o.qty AND i.mvg_cost = i.usd_prc
            """).Should().Be(3, "the opening stock, the supplier invoice and payment demo receipts (0913, 0923) and the inventory statement"
                + " movements (0924), all at the same prices");
        Scalar(connection, """
            SELECT count(*) FROM mm_onhand o JOIN mm_lot l ON l.id = o.lot_id
            WHERE (l.lot_no, o.onhand_qty) IN (('L2611A', 30), ('L2611B', 20))
            """).Should().Be(2);
        Scalar(connection, "SELECT count(*) FROM mm_goods_movement WHERE ref_key = 'DEMO-OPENING' AND mov_type = 'GR'").Should().Be(4);
    }

    [DatabaseFact, Trait("Id", "DB-IT-11")]
    public void UpgradeWithDemo_AddsAnOpenAndAPartlyPaidInvoice_WithTheCountersMovedOn()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM sd_sales_invoice d JOIN bc_customer c ON c.id = d.customer_id AND c.c_name = 'MAPLE HILL SUPPLY'
            WHERE (d.status, d.tot_dn_amt, d.bal_amt) IN (('OP', 95, 95), ('PA', 190, 90))
              AND (SELECT sum(l.dn_amt) FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = d.id) = d.tot_dn_amt
            """).Should().Be(2);
        Scalar(connection, """
            SELECT count(*) FROM sd_ar_clear a JOIN sd_sales_invoice d ON d.id = a.sales_invoice_id
            WHERE d.status = 'PA' AND d.remarks = 'Demo partly paid invoice' AND a.cls_amt = d.tot_dn_amt - d.bal_amt
            """).Should().Be(1, "the paid part is what the demo receipt applied");
        Scalar(connection, """
            SELECT count(*) FROM sys_document_number n
            WHERE (n.trans_type = 'DN' AND n.trans_no = (SELECT max(dn_no) FROM sd_sales_invoice))
               OR (n.trans_type = 'CR' AND n.period = '2611' AND n.trans_no = (SELECT max(cls_ar_no) FROM sd_ar_receipt))
            """).Should().Be(2, "the next invoice and receipt numbers come after the demo ones");
    }

    // 0925 (TASK-SD-036): one receipt of 150.00 applied to two more invoices; the 0910 invoices stay open to import
    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "SD-BR-705"), Trait("Rule", "SD-BR-707")]
    public void UpgradeWithDemo_AddsAReceiptAppliedToTwoInvoices_WithTheirBalancesAndStatus()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM sd_ar_receipt r JOIN bc_customer c ON c.id = r.customer_id AND c.c_name = 'MAPLE HILL SUPPLY'
            WHERE r.ref_no = 'DEMO-1002' AND r.pay_method = 'CHECK' AND (r.receive_amt, r.total_amt, r.dc_amt) = (150, 148, 2)
              AND (SELECT sum(a.cls_amt) FROM sd_ar_clear a WHERE a.ar_receipt_id = r.id) = r.total_amt
              AND (SELECT sum(a.dc_amt) FROM sd_ar_clear a WHERE a.ar_receipt_id = r.id) = r.dc_amt
            """).Should().Be(1);
        Scalar(connection, """
            SELECT count(*) FROM sd_ar_clear a
            JOIN sd_ar_receipt r ON r.id = a.ar_receipt_id AND r.ref_no = 'DEMO-1002'
            JOIN sd_sales_invoice d ON d.id = a.sales_invoice_id
            WHERE (a.seq, d.status, d.tot_dn_amt, d.bal_amt, a.cls_amt, a.dc_amt) IN ((1, 'CL', 120, 0, 118, 2), (2, 'PA', 80, 50, 30, 0))
              AND d.bal_amt = d.tot_dn_amt - a.cls_amt - a.dc_amt
              AND (SELECT sum(l.dn_amt) FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = d.id) = d.tot_dn_amt
            """).Should().Be(2, "each invoice's balance is its total less what the receipt applied");
        Scalar(connection, """
            SELECT count(*) FROM sd_sales_invoice d JOIN bc_customer c ON c.id = d.customer_id AND c.c_name = 'MAPLE HILL SUPPLY'
            WHERE d.type = 'IV' AND d.status <> 'VO' AND d.bal_amt > 0
            """).Should().Be(3, "the two 0910 invoices and the partly received one can still be imported");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-763")]
    public void UpgradeWithDemo_AddsAnOpenSupplierInvoice_AndAReceiptLineNotInvoiced()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM mm_supplier_invoice s JOIN bc_vendor v ON v.id = s.vendor_id
            JOIN sys_document_number n ON n.trans_type = 'VI' AND n.period = '2611' AND n.trans_no >= s.invoice_no
            WHERE v.v_name = 'MAPLE LEAF SUPPLY' AND s.invoice_no = 'VI2611000001' AND s.type = 'INV' AND s.status = 'OP'
              AND s.tot_amt = 45 AND s.bal_amt = 45 AND s.cls_amt = 0
            """).Should().Be(1, "the API numbers the next invoice after the demo ones");
        Scalar(connection, """
            SELECT count(*) FROM mm_goods_receipt g JOIN mm_goods_receipt_line l ON l.goods_receipt_id = g.id
            JOIN sys_document_number n ON n.trans_type = 'GR' AND n.period = '2611' AND n.trans_no >= g.gr_no
            LEFT JOIN mm_supplier_invoice_line s ON s.goods_receipt_line_id = l.id
            WHERE g.ref_no = 'DEMO-PL-2611'
              AND ((l.seq = 1 AND l.invoiced_qty = l.gr_qty AND s.qty = l.gr_qty) OR (l.seq = 2 AND l.invoiced_qty = 0 AND s.id IS NULL))
            """).Should().Be(2, "line 1 is invoiced in full, line 2 is left for Import Receipts");
        Scalar(connection, """
            SELECT count(*) FROM mm_goods_movement m JOIN mm_goods_receipt g ON g.gr_no = m.ref_key
            JOIN bc_location c ON c.id = m.location_id AND c.location_code = '*' JOIN mm_lot l ON l.id = m.lot_id AND l.lot_no = '*'
            WHERE g.ref_no = 'DEMO-PL-2611'
            """).Should().Be(2, "items without Location or Lot management move on '*'");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-951"), Trait("Rule", "MM-BR-955"), Trait("Rule", "MM-BR-961")]
    public void UpgradeWithDemo_AddsAPaymentOfPartOfAnInvoice_AndLeavesTheOtherInvoiceOpen()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM mm_ap_payment p JOIN bc_vendor v ON v.id = p.vendor_id
            JOIN sys_document_number n ON n.trans_type = 'CP' AND n.period = '2611' AND n.trans_no = p.cls_ap_no
            JOIN mm_ap_clear c ON c.ap_payment_id = p.id
            JOIN mm_supplier_invoice s ON s.id = c.supplier_invoice_id
            WHERE v.v_name = 'MAPLE LEAF SUPPLY' AND p.pay_method = 'WIRE_TRANSFER' AND p.pay_amt = 10 AND p.total_amt = 10
              AND c.seq = 1 AND c.cls_amt = 10 AND c.fx_diff_base_amt = 0 AND c.cls_dt = p.cls_dt
              AND s.ref_no = 'MLS-INV-1002' AND s.status = 'PA' AND s.cls_amt = 10 AND s.bal_amt = 12.5 AND s.tot_amt = 22.5
            """).Should().Be(1, "the API numbers the next payment after the demo one");
        Scalar(connection, """
            SELECT count(*) FROM mm_supplier_invoice s JOIN bc_vendor v ON v.id = s.vendor_id
            WHERE v.v_name = 'MAPLE LEAF SUPPLY' AND s.status IN ('OP', 'PA') AND s.bal_amt > 0
            """).Should().Be(2, "Import Invoices offers both on a new payment");
        Scalar(connection, """
            SELECT count(*) FROM mm_goods_receipt g JOIN mm_goods_receipt_line l ON l.goods_receipt_id = g.id
            JOIN mm_supplier_invoice_line s ON s.goods_receipt_line_id = l.id
            WHERE g.ref_no = 'DEMO-PL-2611B' AND l.invoiced_qty = l.gr_qty AND s.qty = l.gr_qty
            """).Should().Be(1, "the paid invoice matches its receipt in full");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-657")]
    public void UpgradeWithDemo_GivesTheDemoItemsAClass_AndTheBoltADeliveryAnUnplannedReceiptAndAVendorReturn()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id
            JOIN sys_code_minor_translation t ON t.minor_id = n.id
            WHERE m.major_code = 'ITEM_CLASS' AND n.minor_code IN ('HARDWARE', 'CABLE', 'MATERIAL') AND t.lang_code IN ('ko', 'en')
            """).Should().Be(6, "the item class select has the codes in both languages");
        Scalar(connection, """
            SELECT count(*) FROM bc_item
            WHERE (item_cd, class) IN (('DEMO-BOLT-10', 'HARDWARE'), ('DEMO-PANEL-01', 'HARDWARE'), ('DEMO-CABLE-LOT', 'CABLE'),
                                       ('DEMO-KIT-01', 'CABLE'), ('DEMO-SET-01', 'CABLE'), ('DEMO-RESIN-LOT', 'MATERIAL'),
                                       ('DEMO-RESIN-LOC', 'MATERIAL'))
            """).Should().Be(7);
        Scalar(connection, """
            SELECT count(*) FROM mm_goods_movement g JOIN bc_item i ON i.id = g.item_id
            WHERE i.item_cd = 'DEMO-BOLT-10' AND g.ref_key = 'DEMO-STATEMENT'
              AND (g.mov_type, g.qty, g.amount) IN (('DN', -100, -45), ('UR', 20, 9), ('VR', -10, -4.5))
            """).Should().Be(3, "the report shows Sales and Other for November");
        Scalar(connection, """
            SELECT count(*) FROM bc_item i
            WHERE i.item_cd = 'DEMO-BOLT-10'
              AND i.onhand_qty = (SELECT sum(qty) FROM mm_goods_movement WHERE item_id = i.id)
              AND i.stk_val = (SELECT sum(amount) FROM mm_goods_movement WHERE item_id = i.id)
            """).Should().Be(1, "the closing of the report equals the on-hand stock (MM-BR-659)");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "SD-BR-201"), Trait("Rule", "SD-BR-206"), Trait("Rule", "SD-BR-209")]
    public void UpgradeWithDemo_AddsAnOpenCreditMemo_StoredNegative_WithTheCounterMovedOn()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM sd_sales_invoice d JOIN bc_customer c ON c.id = d.customer_id AND c.c_name = 'MAPLE HILL SUPPLY'
            JOIN sys_document_number n ON n.trans_type = 'CM' AND n.period = '2611' AND n.trans_no = d.dn_no
            WHERE d.type = 'CM' AND d.status = 'OP' AND d.tot_dn_amt = -20 AND d.bal_amt = d.tot_dn_amt AND d.cm_reason02
              AND NOT d.cm_reason01
              AND (SELECT sum(l.dn_amt) FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = d.id) = d.tot_dn_amt
              AND NOT EXISTS (SELECT 1 FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = d.id AND (l.dn_qty >= 0 OR l.restock))
            """).Should().Be(1, "the API numbers the next Credit Memo after the demo one");
    }

    // 0930 (TASK-BC-048): KRW rates on 2026-12-01 to 2026-12-05 for the exchange rate screen, for the first company
    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "SD-BR-907")]
    public void UpgradeWithDemo_AddsKrwRates_ForTheFirstCompany()
    {
        var result = DatabaseMigrator.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM bc_exchange_rate
            WHERE currency_code = 'KRW' AND rate_dt BETWEEN DATE '2026-12-01' AND DATE '2026-12-05' AND rate > 0
              AND company_id IS NOT DISTINCT FROM (SELECT id FROM bc_company ORDER BY id LIMIT 1)
            """).Should().Be(5, "the exchange rate screen lists them (0930)");
    }

    // 0931 (TASK-MM-004): four demo inventory items with a reorder point, so the purchase simulation screen lists them
    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-501")]
    public void UpgradeWithDemo_GivesFourInventoryItems_AReorderPoint_ForThePurchaseSimulation()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM bc_item
            WHERE (item_cd, reorder_point) IN (('DEMO-BOLT-10', 2000), ('DEMO-CABLE-LOT', 40), ('DEMO-PANEL-01', 10), ('DEMO-RESIN-LOC', 50))
              AND type = 'INVENTORY' AND class IS NOT NULL
            """).Should().Be(4, "the screen lists items with a reorder point above 0 that are not Service, Kit or Set (MM-BR-501)");
    }

    // 0927 (TASK-SD-041): five open invoices of BLUE RIVER MARKET, one per aging bucket on 2026-12-05, the last in KRW
    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "SD-BR-802"), Trait("Rule", "SD-BR-821")]
    public void UpgradeWithDemo_AddsAgingInvoices_InEachBucket_OneInKrw_WithTheCounterMovedOn()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT (string_agg(concat_ws(' ', DATE '2026-12-05' - d.due_dt, d.currency_code, d.bal_amt), ', ' ORDER BY d.due_dt DESC)
                    = '-26 USD 120, 15 USD 80, 46 USD 150, 76 USD 60, 126 KRW 1350000')::int
            FROM sd_sales_invoice d JOIN bc_customer c ON c.id = d.customer_id AND c.c_name = 'BLUE RIVER MARKET'
            WHERE d.type = 'IV' AND d.status = 'OP' AND d.bal_amt = d.tot_dn_amt
              AND (SELECT sum(l.dn_amt) FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = d.id) = d.tot_dn_amt
            """).Should().Be(1, "Current, 1–30, 31–60, 61–90 and over 90 days each have one invoice");
        Scalar(connection, """
            SELECT count(*) FROM sys_document_number n
            WHERE n.trans_type = 'DN' AND n.trans_no = (SELECT max(dn_no) FROM sd_sales_invoice WHERE dn_no ~ '^DN[0-9]{7}$')
            """).Should().Be(1, "the API numbers the next invoice after the demo ones");
    }

    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-712")]
    public void UpgradeWithDemo_AddsLocationsInAndNotInUse_AndEveryWarehouseHasItsStar()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM bc_location l JOIN bc_warehouse w ON w.id = l.warehouse_id
            WHERE (w.is_default AND (l.location_code, l.use_yn) IN (('A-01', true), ('A-02', true), ('B-01', false)))
               OR (w.warehouse_code = 'EAST' AND l.location_code = 'E-01')
            """).Should().Be(4, "the Location screen shows shelves in use and one not in use (0914)");
        Scalar(connection, """
            SELECT count(*) FROM bc_warehouse w
            WHERE NOT EXISTS (SELECT 1 FROM bc_location l WHERE l.warehouse_id = w.id AND l.location_code = '*' AND l.is_system)
            """).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-916")]
    public void UpgradeWithDemo_AddsActivePalletsOfTheCableLots_WithinTheirBalances()
    {
        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM mm_pallet p JOIN mm_lot l ON l.id = p.lot_id
            JOIN mm_pallet_event e ON e.pallet_id = p.id AND e.event_type = 'CREATE' AND e.qty = p.qty
            WHERE p.status = 'ACTIVE'
              AND (p.pallet_no, l.lot_no, p.qty) IN (('PL2611990001', 'L2611A', 4), ('PL2611990002', 'L2611A', 4), ('PL2611990003', 'L2611B', 3))
            """).Should().Be(3, "the Pallet screen merges two Pallets of one lot and refuses the other lot (0917)");
        Scalar(connection, """
            SELECT count(*) FROM (SELECT item_id, warehouse_id, location_id, lot_id, sum(qty) AS qty FROM mm_pallet
                                  WHERE status = 'ACTIVE' GROUP BY item_id, warehouse_id, location_id, lot_id) p
            LEFT JOIN mm_onhand o USING (item_id, warehouse_id, location_id, lot_id)
            WHERE coalesce(o.onhand_qty, 0) < p.qty
            """).Should().Be(0);
    }

    // 0928 (TASK-BC-038): two HARDWARE groups; the bolt is in the first, so the screen refuses to delete it (MM-BR-814)
    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-810"), Trait("Rule", "MM-BR-814")]
    public void UpgradeWithDemo_AddsAlternateItemGroups_OneWithTheBolt()
    {
        var result = DatabaseMigrator.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM bc_alternate_item_group
            WHERE class = 'HARDWARE' AND alt_item_group_cd IN ('DEMO-FASTENER', 'DEMO-SPARE')
            """).Should().Be(2);
        Scalar(connection, """
            SELECT count(*) FROM bc_item i JOIN bc_alternate_item_group g ON g.id = i.alternate_item_group_id
            WHERE i.item_cd = 'DEMO-BOLT-10' AND g.alt_item_group_cd = 'DEMO-FASTENER'
            """).Should().Be(1, "a group with items can't be deleted (0928)");
    }

    // 0929 (TASK-BC-024): the cable reel is in its own group, so adding it to the bolt's group asks to move it (MM-BR-812)
    [DatabaseFact, Trait("Id", "DB-IT-12"), Trait("Rule", "MM-BR-812")]
    public void UpgradeWithDemo_PutsTheCableReelInItsOwnAlternateItemGroup()
    {
        var result = DatabaseMigrator.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM bc_item i JOIN bc_alternate_item_group g ON g.id = i.alternate_item_group_id
            WHERE i.item_cd = 'DEMO-CABLE-LOT' AND g.alt_item_group_cd = 'DEMO-ALT-CABLE' AND g.class = 'CABLE'
            """).Should().Be(1, "the reel moves from DEMO-ALT-CABLE when added to DEMO-FASTENER (0929)");
    }

    // 0933 (TASK-MM-064): an open purchase request with a line wishing MAPLE LEAF SUPPLY and a line with no wished vendor, for
    // "요청 가져오기" on the purchase order screen. The request needs a company and a user, so a new installation gets none; a
    // database that has both (as the development server) gets one per company
    [DatabaseFact, Trait("Id", "DB-IT-11"), Trait("Rule", "MM-BR-554")]
    public void UpgradeWithDemo_AddsAnOpenPurchaseRequest_ForEachCompanyWithAUser()
    {
        SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog()).Successful.Should().BeTrue();
        using (var before = new NpgsqlConnection(_connectionString))
        {
            before.Open();
            Scalar(before, "SELECT count(*) FROM mm_purchase_request").Should().Be(0, "a new installation has no company or user yet");
        }
        // The company takes over the rows written without one, as the migration does once a company exists (Seed 0745); the
        // demo documents keep --set-country from running (BC-BR-313)
        Execute(_connectionString, """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('MAIN', 'Quro', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't');
            SELECT sys_enforce_company_key();
            INSERT INTO sys_app_user (company_id, userid, password_hash, role_id, default_warehouse_id, created_by, updated_by)
            SELECT c.id, 'demo-user', 'h', (SELECT r.id FROM sys_role r WHERE r.company_id = c.id ORDER BY r.id LIMIT 1),
                   (SELECT w.id FROM bc_warehouse w WHERE w.company_id = c.id AND w.is_default), 't', 't'
            FROM bc_company c;
            DELETE FROM schemaversions_demo WHERE scriptname LIKE '%.0933_demo_mm_purchase_request.sql';
            """);

        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM mm_purchase_request r
            JOIN mm_purchase_request_line l ON l.purchase_request_id = r.id AND l.company_id = r.company_id
            JOIN bc_item i ON i.id = l.item_id
            LEFT JOIN bc_vendor v ON v.id = l.vendor_id
            WHERE r.request_no = 'DEMO-PR-IMPORT' AND r.status = 'OP' AND l.ordered_qty = 0
              AND ((l.seq, i.item_cd, l.qty, v.v_name) = (1, 'DEMO-BOLT-10', 300, 'MAPLE LEAF SUPPLY')
                   OR (l.seq = 2 AND i.item_cd = 'DEMO-RESIN-LOC' AND l.qty = 40 AND l.vendor_id IS NULL))
            """).Should().Be(2, "the vendor's order can import both lines; another vendor's only the second (MM-BR-554)");
    }

    // 0928, 0929 and 0932 on a database that has a company (as the development server): company_id is NOT NULL there (Seed 0745),
    // so the rows are written for the first company, matched to that company's codes, items, customer and business place
    [DatabaseFact, Trait("Id", "DB-IT-11")]
    public void UpgradeWithDemo_OnADatabaseWithACompany_WritesTheAlternateGroupsAndDraftOrders_ForTheFirstCompany()
    {
        SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog()).Successful.Should().BeTrue();
        // The company takes over the rows written without one (Seed 0745); then the rows of the three scripts are taken away
        // and their journal rows removed, so the next run writes them again with company_id NOT NULL in force
        Execute(_connectionString, """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('MAIN', 'Quro', 'US', 'USD', 'en', 'America/New_York', 't', 't');
            SELECT sys_enforce_company_key();
            DELETE FROM sd_sales_order_line l USING sd_sales_order o WHERE o.id = l.sales_order_id AND o.so_no LIKE 'DEMO-SO-DR%';
            DELETE FROM sd_sales_order WHERE so_no LIKE 'DEMO-SO-DR%';
            UPDATE bc_item SET alternate_item_group_id = NULL WHERE item_cd IN ('DEMO-BOLT-10', 'DEMO-CABLE-LOT');
            DELETE FROM bc_alternate_item_group WHERE alt_item_group_cd IN ('DEMO-FASTENER', 'DEMO-SPARE', 'DEMO-ALT-CABLE');
            DELETE FROM schemaversions_demo WHERE scriptname LIKE '%.0928_demo_bc_alternate_item_group.sql'
                OR scriptname LIKE '%.0929_demo_bc_alternate_item.sql' OR scriptname LIKE '%.0932_demo_sd_sales_order_drafts.sql';
            """);

        var result = SchemaLock.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        Scalar(connection, """
            SELECT count(*) FROM bc_item i JOIN bc_alternate_item_group g ON g.id = i.alternate_item_group_id
            JOIN bc_company b ON b.id = g.company_id AND b.company_code = 'MAIN'
            WHERE (i.item_cd, g.alt_item_group_cd) IN (('DEMO-BOLT-10', 'DEMO-FASTENER'), ('DEMO-CABLE-LOT', 'DEMO-ALT-CABLE'))
            """).Should().Be(2, "0928 and 0929 put the bolt and the reel in their groups of the company");
        Scalar(connection, """
            SELECT count(*) FROM sd_sales_order o
            JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
            JOIN bc_company b ON b.id = o.company_id AND b.company_code = 'MAIN'
            WHERE o.so_no IN ('DEMO-SO-DR1', 'DEMO-SO-DR2') AND o.confirm_status = 'DR'
            """).Should().Be(2, "0932 writes both draft orders with their line for the company");
    }

    public void Dispose()
    {
        if (_connectionString.Length > 0)
        {
            SchemaLock.DropSchema(TestDatabase.ConnectionString!, _schema);
        }
    }

    private static long Scalar(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    // The schema is the t_<guid> this class made (not outside input)
    private static void Execute(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
