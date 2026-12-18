using System.Data;
using System.Diagnostics;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Home;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Common.Home;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.Home;

/// <summary>
/// Home summary reads on real PostgreSQL (TASK-CORE-039, app-shell.md 7.1, 7.2). Each test makes a company of its own with its
/// basic data and documents of every status in one transaction that is rolled back, so the counts are exact.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class HomeSummaryRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 12);

    private IHomeSummaryRepository Repository => db.Get<IHomeSummaryRepository>();

    [DatabaseFact, Trait("Id", "CORE-039-IT-01")]
    public async Task SalesOrders_SumTheBaseTotalOfThePeriod_AndCountByStatus()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var company = await SeedAsync(tx);

        // The order of 30 November and of 13 December are outside the period; the CL order is not open
        (await Repository.SumSalesOrderBaseAmtAsync(From, To, company, tx, None)).Should().Be(300.75m);
        (await Repository.SumSalesOrderBaseAmtAsync(From.AddDays(-1), From.AddDays(-1), company, tx, None)).Should().Be(1_000m);
        (await Repository.SumSalesOrderBaseAmtAsync(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), company, tx, None)).Should().Be(0m);
        (await Repository.CountOpenSalesOrdersAsync(company, tx, None)).Should().Be(new HomeOpenSalesOrderCounts(2, 1));
    }

    [DatabaseFact, Trait("Id", "CORE-039-IT-02")]
    public async Task TheStepCounts_TakeOnlyTheWaitingStatuses()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var company = await SeedAsync(tx);

        (await Repository.CountDraftPurchaseOrdersAsync(company, tx, None)).Should().Be(2);
        (await Repository.CountPurchaseOrdersToReceiveAsync(company, tx, None)).Should().Be(2);
        // Receipts 1 and 4 have a line with a quantity left to match; 2 is invoiced and 3 returned and invoiced in full
        (await Repository.CountReceiptsToInvoiceAsync(company, tx, None)).Should().Be(2);
        (await Repository.CountShipmentsToBillAsync(company, tx, None)).Should().Be(2);
        (await Repository.CountSalesInvoicesToCollectAsync(company, tx, None)).Should().Be(2);
        (await Repository.FindOpenSupplierInvoicesAsync(company, tx, None)).Should().BeEquivalentTo(
            [new HomeOpenInvoice(500m, 500m, 500m), new HomeOpenInvoice(10_000m, 7.41m, 3_333m)]);
    }

    [DatabaseFact, Trait("Id", "CORE-039-IT-03")]
    public async Task NegativeStock_CountsItemAndWarehousePairsWhoseLotsAddUpBelowZero()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var company = await SeedAsync(tx);

        // Item A: −5 and +3 in two lots → −2; item B: −1 and +4 → 3, not negative
        (await Repository.CountNegativeStockAsync(company, tx, None)).Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "CORE-039-IT-04")]
    public async Task EveryRead_IsTheCompanysOnly_AndTheWholeSummaryAnswersWithin500ms()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var company = await SeedAsync(tx);
        var other = await SeedAsync(tx);

        var watch = Stopwatch.StartNew();
        var amount = await Repository.SumSalesOrderBaseAmtAsync(From, To, company, tx, None);
        var open = await Repository.CountOpenSalesOrdersAsync(company, tx, None);
        var negative = await Repository.CountNegativeStockAsync(company, tx, None);
        var invoices = await Repository.FindOpenSupplierInvoicesAsync(company, tx, None);
        var counts = new[]
        {
            await Repository.CountDraftPurchaseOrdersAsync(company, tx, None),
            await Repository.CountPurchaseOrdersToReceiveAsync(company, tx, None),
            await Repository.CountReceiptsToInvoiceAsync(company, tx, None),
            await Repository.CountShipmentsToBillAsync(company, tx, None),
            await Repository.CountSalesInvoicesToCollectAsync(company, tx, None),
        };
        watch.Stop();

        // The second company's documents do not add up in the first
        (amount, open, negative, invoices.Count).Should().Be((300.75m, new HomeOpenSalesOrderCounts(2, 1), 1, 2));
        counts.Should().Equal(2, 2, 2, 2, 2);
        (await Repository.CountDraftPurchaseOrdersAsync(other, tx, None)).Should().Be(2);
        (await Repository.CountDraftPurchaseOrdersAsync(company + other + 1_000_000, tx, None)).Should().Be(0);
        watch.ElapsedMilliseconds.Should().BeLessThan(500);
    }

    [DatabaseFact, Trait("Id", "BC-UT-611"), Trait("Id", "BC-UT-602")]
    public async Task Drafts_AreCountedAsPendingConfirm_OnlyForTheCompany_AndNotInTheConfirmedCounts()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var company = await SeedAsync(tx);
        var other = await SeedAsync(tx);
        // Without drafts every count is zero
        (await Repository.CountDraftDocumentsAsync(company, tx, None)).Should().Be(new HomeDraftDocumentCounts(0, 0, 0, 0));

        await SeedDraftsAsync(tx, company, salesOrders: 2);
        await SeedDraftsAsync(tx, other, salesOrders: 3);

        // Two draft sales orders and one draft of each other document; the other company's drafts are not counted
        (await Repository.CountDraftDocumentsAsync(company, tx, None)).Should().Be(new HomeDraftDocumentCounts(2, 1, 1, 1));
        (await Repository.CountDraftDocumentsAsync(other, tx, None)).Should().Be(new HomeDraftDocumentCounts(3, 1, 1, 1));
        // BC-BR-602: the drafts (open, dated in the period, with quantities left) leave the KPIs and step counts unchanged
        (await Repository.SumSalesOrderBaseAmtAsync(From, To, company, tx, None)).Should().Be(300.75m);
        (await Repository.CountOpenSalesOrdersAsync(company, tx, None)).Should().Be(new HomeOpenSalesOrderCounts(2, 1));
        (await Repository.CountReceiptsToInvoiceAsync(company, tx, None)).Should().Be(2);
        (await Repository.CountShipmentsToBillAsync(company, tx, None)).Should().Be(2);
        (await Repository.FindOpenSupplierInvoicesAsync(company, tx, None)).Should().HaveCount(2);
    }

    // Draft (confirm status DR) copies of the seeded open documents: the given number of sales orders and one shipment, goods
    // receipt (with a line left to match) and supplier invoice
    private static async Task SeedDraftsAsync(IDbTransaction tx, long company, int salesOrders)
    {
        await tx.Connection!.ExecuteAsync(
            """
            INSERT INTO sd_sales_order (company_id, so_no, status, customer_id, so_dt, currency_code, exchange_rate, tot_base_amt,
                                        business_place_id, confirm_status, created_by, updated_by)
            SELECT o.company_id, o.so_no || '-D' || n, 'SO', o.customer_id, DATE '2026-12-05', o.currency_code, 1, 999,
                   o.business_place_id, 'DR', 't', 't'
            FROM (SELECT * FROM sd_sales_order WHERE company_id = @company ORDER BY id LIMIT 1) o, generate_series(1, @salesOrders) n;

            INSERT INTO sd_shipment (company_id, ship_no, status, billing_flow, customer_id, ship_dt, warehouse_id, currency_code,
                                     exchange_rate, business_place_id, confirm_status, created_by, updated_by)
            SELECT company_id, ship_no || '-D', 'OP', billing_flow, customer_id, ship_dt, warehouse_id, currency_code, 1,
                   business_place_id, 'DR', 't', 't'
            FROM sd_shipment WHERE company_id = @company ORDER BY id LIMIT 1;

            WITH g AS (INSERT INTO mm_goods_receipt (company_id, gr_no, type, vendor_id, gr_dt, warehouse_id, currency_code, exchange_rate,
                                                     business_place_id, confirm_status, created_by, updated_by)
                       SELECT company_id, gr_no || '-D', 'ITEM', vendor_id, gr_dt, warehouse_id, currency_code, 1, business_place_id, 'DR',
                              't', 't'
                       FROM mm_goods_receipt WHERE company_id = @company ORDER BY id LIMIT 1
                       RETURNING id)
            INSERT INTO mm_goods_receipt_line (company_id, goods_receipt_id, seq, item_id, warehouse_id, location_id, lot_id,
                                               gr_qty, gr_prc, gr_amt, tax_code_id, invoiced_qty, returned_qty, created_by, updated_by)
            SELECT l.company_id, g.id, 1, l.item_id, l.warehouse_id, l.location_id, l.lot_id, 4, 1, 4, l.tax_code_id, 0, 0, 't', 't'
            FROM g, (SELECT * FROM mm_goods_receipt_line WHERE company_id = @company ORDER BY id LIMIT 1) l;

            INSERT INTO mm_supplier_invoice (company_id, invoice_no, type, status, vendor_id, business_place_id, ref_no, invoice_dt,
                                             due_dt, currency_code, exchange_rate, tot_amt, tot_base_amt, bal_amt, confirm_status,
                                             created_by, updated_by)
            SELECT company_id, invoice_no || '-D', 'INV', 'OP', vendor_id, business_place_id, ref_no || '-D', invoice_dt, due_dt,
                   currency_code, 1, 100, 100, 100, 'DR', 't', 't'
            FROM mm_supplier_invoice WHERE company_id = @company ORDER BY id LIMIT 1;
            """,
            new { company, salesOrders }, tx);
    }

    // A new KR company with its basic data (default warehouse and location, business place, NONE tax code) and documents of
    // every status; numbers are unique per run
    private static async Task<long> SeedAsync(IDbTransaction tx)
    {
        var connection = tx.Connection!;
        var code = "H" + Guid.NewGuid().ToString("N")[..9].ToUpperInvariant();
        var company = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES (@code, 'Home summary ' || @code, 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            new { code }, tx);
        await connection.ExecuteAsync("SELECT sys_create_company_basic_data(@company)", new { company }, tx);

        await connection.ExecuteAsync(
            """
            WITH k AS (SELECT w.id AS warehouse_id, loc.id AS location_id, b.id AS place_id, x.id AS tax_id
                       FROM bc_warehouse w
                       JOIN bc_location loc ON loc.warehouse_id = w.id AND loc.location_code = '*'
                       JOIN bc_business_place b ON b.company_id = w.company_id AND b.is_default
                       JOIN bc_tax_code x ON x.company_id = w.company_id AND x.tax_code = 'NONE'
                       WHERE w.company_id = @company AND w.is_default),
                 v AS (INSERT INTO bc_vendor (company_id, v_name, currency_code, created_by, updated_by)
                       VALUES (@company, @code || ' VENDOR', 'KRW', 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (company_id, c_name, created_by, updated_by)
                       VALUES (@company, @code || ' CUSTOMER', 't', 't') RETURNING id),
                 ia AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                        VALUES (@company, @code || '-A', 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 ib AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                        VALUES (@company, @code || '-B', 'Nut', 'INVENTORY', 't', 't') RETURNING id),
                 la AS (INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by)
                        SELECT @company, ia.id, n, 't', 't' FROM ia, (VALUES ('*'), ('L2')) l(n) RETURNING id, item_id, lot_no),
                 lb AS (INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by)
                        SELECT @company, ib.id, n, 't', 't' FROM ib, (VALUES ('*'), ('L2')) l(n) RETURNING id, item_id, lot_no),
                 oh AS (INSERT INTO mm_onhand (company_id, item_id, warehouse_id, location_id, lot_id, onhand_qty, created_by, updated_by)
                        SELECT @company, l.item_id, k.warehouse_id, k.location_id, l.id, l.qty, 't', 't'
                        FROM (SELECT id, item_id, CASE WHEN lot_no = '*' THEN -5 ELSE 3 END AS qty FROM la
                              UNION ALL
                              SELECT id, item_id, CASE WHEN lot_no = '*' THEN -1 ELSE 4 END FROM lb) l
                        CROSS JOIN k),
                 so AS (INSERT INTO sd_sales_order (company_id, so_no, status, customer_id, so_dt, currency_code, exchange_rate, tot_base_amt,
                                                    business_place_id, created_by, updated_by)
                        SELECT @company, @code || '-SO' || o.n, o.status, c.id, o.dt, 'KRW', 1, o.amt, k.place_id, 't', 't'
                        FROM c, k, (VALUES (1, 'SO', DATE '2026-11-30', 1000), (2, 'SO', DATE '2026-12-01', 100.5),
                                           (3, 'RE', DATE '2026-12-12', 200.25), (4, 'CL', DATE '2026-12-13', 50)) o(n, status, dt, amt)
                        RETURNING id),
                 po AS (INSERT INTO mm_purchase_order (company_id, po_no, status, vendor_id, po_dt, currency_code, exchange_rate,
                                                       business_place_id, created_by, updated_by)
                        SELECT @company, @code || '-PO' || p.n, p.status, v.id, DATE '2026-12-01', 'KRW', 1, k.place_id, 't', 't'
                        FROM v, k, (VALUES (1, 'DR'), (2, 'DR'), (3, 'PO'), (4, 'RE'), (5, 'CL'), (6, 'CN')) p(n, status)
                        RETURNING id),
                 gr AS (INSERT INTO mm_goods_receipt (company_id, gr_no, type, vendor_id, gr_dt, warehouse_id, currency_code, exchange_rate,
                                                      business_place_id, created_by, updated_by)
                        SELECT @company, @code || '-GR' || g.n, 'ITEM', v.id, DATE '2026-12-01', k.warehouse_id, 'KRW', 1, k.place_id, 't', 't'
                        FROM v, k, generate_series(1, 4) g(n)
                        RETURNING id, gr_no),
                 gl AS (INSERT INTO mm_goods_receipt_line (company_id, goods_receipt_id, seq, item_id, warehouse_id, location_id, lot_id,
                                                           gr_qty, gr_prc, gr_amt, tax_code_id, invoiced_qty, returned_qty, created_by, updated_by)
                        SELECT @company, gr.id, x.seq, la.item_id, k.warehouse_id, k.location_id, la.id, x.qty, 1, x.qty, k.tax_id,
                               x.invoiced, x.returned, 't', 't'
                        FROM gr
                        JOIN (VALUES ('-GR1', 1, 4, 0, 0), ('-GR2', 1, 4, 4, 0), ('-GR3', 1, 4, 3, 1),
                                     ('-GR4', 1, 4, 4, 0), ('-GR4', 2, 2, 1, 0)) x(suffix, seq, qty, invoiced, returned)
                          ON gr.gr_no = @code || x.suffix
                        CROSS JOIN k
                        CROSS JOIN (SELECT * FROM la WHERE lot_no = '*') la),
                 si AS (INSERT INTO mm_supplier_invoice (company_id, invoice_no, type, status, vendor_id, business_place_id, ref_no,
                                                         invoice_dt, due_dt, currency_code, exchange_rate, tot_amt, tot_base_amt, bal_amt,
                                                         created_by, updated_by)
                        SELECT @company, @code || '-SI' || s.n, s.type, s.status, v.id, k.place_id, @code || '-REF' || s.n,
                               DATE '2026-12-01', DATE '2026-12-31', s.cur, s.rate, s.tot, s.tot_base, s.bal, 't', 't'
                        FROM v, k, (VALUES (1, 'INV', 'OP', 'KRW', 1, 500, 500, 500),
                                           (2, 'INV', 'PA', 'USD', 0.000741, 10000, 7.41, 3333),
                                           (3, 'INV', 'CL', 'KRW', 1, 90, 90, 0),
                                           (4, 'INV', 'VO', 'KRW', 1, 70, 70, 70),
                                           (5, 'DM', 'OP', 'KRW', 1, -20, -20, -20)) s(n, type, status, cur, rate, tot, tot_base, bal)
                        RETURNING id),
                 sh AS (INSERT INTO sd_shipment (company_id, ship_no, status, billing_flow, customer_id, ship_dt, warehouse_id, currency_code,
                                                 exchange_rate, business_place_id, created_by, updated_by)
                        SELECT @company, @code || '-SH' || s.n, s.status, 'SHIP_THEN_BILL', c.id, DATE '2026-12-01', k.warehouse_id, 'KRW', 1,
                               k.place_id, 't', 't'
                        FROM c, k, (VALUES (1, 'OP'), (2, 'PB'), (3, 'BL'), (4, 'VO')) s(n, status)
                        RETURNING id)
            INSERT INTO sd_sales_invoice (company_id, dn_no, type, status, customer_id, dn_dt, warehouse_id, currency_code, exchange_rate,
                                          business_place_id, tot_dn_amt, bal_amt, created_by, updated_by)
            SELECT @company, @code || '-DN' || d.n, d.type, d.status, c.id, DATE '2026-12-01', k.warehouse_id, 'KRW', 1, k.place_id,
                   d.tot, d.bal, 't', 't'
            FROM c, k, (VALUES (1, 'IV', 'OP', 10, 10), (2, 'IV', 'PA', 10, 4), (3, 'IV', 'CL', 10, 0), (4, 'CM', 'OP', -5, -5)) d(n, type, status, tot, bal)
            """,
            new { company, code }, tx);
        return company;
    }
}
