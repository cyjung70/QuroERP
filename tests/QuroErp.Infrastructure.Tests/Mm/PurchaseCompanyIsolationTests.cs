using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.GoodsReceipts;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.SupplierInvoices;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm;

/// <summary>
/// Two companies in one database: purchase orders, goods receipts and supplier invoices belong to one company, a document of one
/// company cannot name the other's vendor, item, warehouse, purchase order line or receipt line (the services answer 422
/// Common-E-006, as for an id that does not exist), and each company numbers its documents from 1 (TASK-CORE-097,
/// purchase-order.md, goods-receipt.md, supplier-invoice.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class PurchaseCompanyIsolationTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 20);

    [DatabaseFact, Trait("Id", "CORE-097-IT-01")]
    public async Task ADocumentOfOneCompany_CannotNameTheOthersVendorItemWarehousePoLineOrReceiptLine()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsDocumentsAsync(tx, us);
        var orders = db.Get<IPurchaseOrderRepository>();
        var receipts = db.Get<IGoodsReceiptRepository>();
        var invoices = db.Get<ISupplierInvoiceRepository>();

        // The US company finds its own rows
        (await orders.FindVendorAsync(d.Vendor, us, tx, None)).Should().NotBeNull();
        (await receipts.LockPoLinesAsync([d.PoLine], us, tx, None)).Should().ContainSingle();
        (await invoices.LockReceiptLinesAsync([d.GrLine], us, tx, None)).Should().ContainSingle();

        // The KR company finds none of them
        (await orders.FindVendorAsync(d.Vendor, kr, tx, None)).Should().BeNull();
        (await orders.FindPrintVendorAsync(d.Vendor, kr, tx, None)).Should().BeNull();
        (await orders.FindItemTypesAsync([d.Item], kr, tx, None)).Should().BeEmpty();
        (await orders.FindVendorPricesAsync("ISOVP", [d.Item], kr, tx, None)).Should().BeEmpty();
        (await orders.FindUsableWarehousesAsync([d.Warehouse], kr, tx, None)).Should().BeEmpty();
        (await receipts.FindVendorAsync(d.Vendor, kr, tx, None)).Should().BeNull();
        (await receipts.FindItemTypesAsync([d.Item], kr, tx, None)).Should().BeEmpty();
        (await receipts.FindUsableWarehousesAsync([d.Warehouse], kr, tx, None)).Should().BeEmpty();
        (await receipts.LockPoLinesAsync([d.PoLine], kr, tx, None)).Should().BeEmpty();
        (await invoices.FindVendorAsync(d.Vendor, kr, tx, None)).Should().BeNull();
        (await invoices.LockReceiptLinesAsync([d.GrLine], kr, tx, None)).Should().BeEmpty();

        // Each company's own default warehouse and over-receipt setting
        (await receipts.FindDefaultWarehouseAsync("nobody", kr, tx, None)).Should().NotBeNull().And.NotBe(d.Warehouse);
        (await receipts.FindOverReceiptModeAsync(kr, tx, None)).Should().NotBeNull();
    }

    [DatabaseFact, Trait("Id", "CORE-097-IT-02")]
    public async Task OneCompany_CannotFindChangeOrDeleteTheOthersDocuments()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsDocumentsAsync(tx, us);
        var orders = db.Get<IPurchaseOrderRepository>();
        var receipts = db.Get<IGoodsReceiptRepository>();
        var invoices = db.Get<ISupplierInvoiceRepository>();
        var po = (await orders.FindAsync(d.Po, false, us, tx, None))!;
        var gr = (await receipts.FindAsync(d.Gr, false, us, tx, None))!;

        (await orders.FindAsync(d.Po, true, kr, tx, None)).Should().BeNull();
        (await orders.FindLinesAsync(d.Po, kr, tx, None)).Should().BeEmpty();
        (await orders.SearchAsync(new(null, null, null, null, null), 500, kr, tx, None)).Should().NotContain(r => r.Id == d.Po);
        (await orders.SetStatusAsync(d.Po, PoStatus.Cancelled, po.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await orders.DeleteAsync(d.Po, po.UpdatedAt, kr, tx, None)).Should().BeFalse();

        (await receipts.FindAsync(d.Gr, true, kr, tx, None)).Should().BeNull();
        (await receipts.FindLinesAsync(d.Gr, kr, tx, None)).Should().BeEmpty();
        (await receipts.SearchAsync(new(null, null, null, null), 500, kr, tx, None)).Should().NotContain(r => r.Id == d.Gr);
        (await receipts.FindOpenPoLinesAsync(null, null, kr, tx, None)).Should().NotContain(l => l.PurchaseOrderLineId == d.PoLine);
        (await receipts.FindPdaPoAsync(d.PoNo, null, kr, tx, None)).Should().BeNull();
        (await receipts.TouchAsync(d.Gr, gr.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await receipts.DeleteAsync(d.Gr, gr.UpdatedAt, kr, tx, None)).Should().BeFalse();
        await receipts.AddReceiptQtyAsync(new Dictionary<long, decimal> { [d.PoLine] = 5m }, "t", kr, tx, None);

        (await invoices.FindOpenReceiptLinesAsync(d.Vendor, null, null, kr, tx, None)).Should().BeEmpty();
        (await invoices.SearchAsync(new(null, null, null, null), 500, kr, tx, None)).Should().BeEmpty();

        // The US rows are as they were
        (await orders.FindAsync(d.Po, false, us, tx, None))!.Status.Should().Be(po.Status);
        (await receipts.FindAsync(d.Gr, false, us, tx, None)).Should().NotBeNull();
        (await receipts.LockPoLinesAsync([d.PoLine], us, tx, None)).Single().ReceivedQty.Should().Be(0m);
        (await receipts.FindOpenPoLinesAsync(null, d.PoNo, us, tx, None)).Should().ContainSingle(l => l.PurchaseOrderLineId == d.PoLine);
        (await invoices.FindOpenReceiptLinesAsync(d.Vendor, null, null, us, tx, None)).Should().ContainSingle();
    }

    [DatabaseFact, Trait("Id", "CORE-097-IT-03")]
    public async Task BothCompanies_NumberTheirPurchaseOrdersOfAMonthFromOne()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var month = new DateOnly(2031, 3, 15);
        var usNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(us));
        var krNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(kr));

        var usFirst = await usNumbers.NextAsync(DocumentNumberFormat.PurchaseOrder, month, "t", tx, None);
        var krFirst = await krNumbers.NextAsync(DocumentNumberFormat.PurchaseOrder, month, "t", tx, None);
        var usSecond = await usNumbers.NextAsync(DocumentNumberFormat.PurchaseOrder, month, "t", tx, None);
        var krSecond = await krNumbers.NextAsync(DocumentNumberFormat.PurchaseOrder, month, "t", tx, None);

        krFirst.Should().Be(usFirst).And.EndWith("1");
        krSecond.Should().Be(usSecond).And.NotBe(usFirst);
    }

    private sealed record UsDocuments(
        long Vendor, long Item, long Warehouse, long Po, string PoNo, long PoLine, long Gr, long GrLine);

    // A vendor, an item, an approved purchase order with one line and a goods receipt of that line, all of the US company
    private static async Task<UsDocuments> UsDocumentsAsync(IDbTransaction tx, long us)
    {
        var connection = tx.Connection!;
        return await connection.QuerySingleAsync<UsDocuments>(
            """
            WITH v AS (INSERT INTO bc_vendor (company_id, v_name, currency_code, vendor_price, created_by, updated_by)
                       VALUES (@us, 'ISO PURCHASE VENDOR', 'USD', 'ISOVP', 't', 't') RETURNING id),
                 i AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                       VALUES (@us, 'ISO-PUR-ITEM', 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 lt AS (INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by)
                        SELECT @us, id, '*', 't', 't' FROM i RETURNING id),
                 w AS (SELECT id FROM bc_warehouse WHERE company_id = @us AND is_default),
                 l AS (SELECT l.id FROM bc_location l JOIN w ON w.id = l.warehouse_id WHERE l.location_code = '*'),
                 t AS (SELECT id FROM bc_tax_code WHERE company_id = @us AND tax_code = 'NONE'),
                 b AS (SELECT id FROM bc_business_place WHERE company_id = @us AND is_default),
                 p AS (INSERT INTO mm_purchase_order (company_id, po_no, status, vendor_id, po_dt, currency_code, exchange_rate,
                                                      business_place_id, created_by, updated_by)
                       SELECT @us, 'ISO-PO-1', 'PO', v.id, @Day, 'USD', 1, b.id, 't', 't' FROM v, b RETURNING id, po_no),
                 pl AS (INSERT INTO mm_purchase_order_line (company_id, purchase_order_id, seq, item_id, po_qty, po_prc, po_amt,
                                                            tax_code_id, warehouse_id, created_by, updated_by)
                        SELECT @us, p.id, 1, i.id, 10, 2, 20, t.id, w.id, 't', 't' FROM p, i, t, w RETURNING id),
                 g AS (INSERT INTO mm_goods_receipt (company_id, gr_no, type, vendor_id, gr_dt, warehouse_id, currency_code, exchange_rate,
                                                     business_place_id, created_by, updated_by)
                       SELECT @us, 'ISO-GR-1', 'ITEM', v.id, @Day, w.id, 'USD', 1, b.id, 't', 't' FROM v, w, b RETURNING id),
                 gl AS (INSERT INTO mm_goods_receipt_line (company_id, goods_receipt_id, seq, item_id, warehouse_id, location_id, lot_id,
                                                           gr_qty, gr_prc, gr_amt, tax_code_id, created_by, updated_by)
                        SELECT @us, g.id, 1, i.id, w.id, l.id, lt.id, 4, 2, 8, t.id, 't', 't' FROM g, i, lt, w, l, t RETURNING id)
            SELECT (SELECT id FROM v) AS vendor, (SELECT id FROM i) AS item, (SELECT id FROM w) AS warehouse, (SELECT id FROM p) AS po,
                   (SELECT po_no FROM p) AS po_no, (SELECT id FROM pl) AS po_line, (SELECT id FROM g) AS gr, (SELECT id FROM gl) AS gr_line
            """,
            new { us, Day },
            tx);
    }

    // The fixture company and a second one with its basic data (business place, warehouses, NONE tax code, inventory setting);
    // the transaction rolls both back
    private async Task<(long Us, long Kr)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var kr = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ISO-KR', 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        await tx.Connection!.ExecuteAsync("SELECT sys_create_company_basic_data(@kr)", new { kr }, tx);
        return (db.Company.CompanyId, kr);
    }

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }
}
