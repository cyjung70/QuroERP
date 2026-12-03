using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Assemblies;
using QuroErp.Application.Sd.SalesInvoices;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.SalesInvoices;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd;

/// <summary>
/// Two companies in one database: a shipment or sales invoice of one company cannot take the other company's sales order, invoice
/// or shipment lines (the service answers 422, as for an id that does not exist), neither finds, changes, voids or deletes the
/// other's shipments, invoices and Set assemblies, the PDA issue does not find the other's document numbers, and each company
/// numbers its shipments, invoices and assemblies from 1, with movements of the same document number kept apart
/// (TASK-CORE-100, shipment.md, sales-invoice.md, pda-issue.md, assembly.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class SdDocumentCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string SoNo = "ISO-SO-1";
    private const string DnNo = "ISO-INV-1";
    private const string ShipNo = "ISO-SH-1";
    private const string AssemblyNo = "ISO-AS-1";

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 20);

    [DatabaseFact, Trait("Id", "CORE-100-IT-01")]
    public async Task OneCompany_CannotTakeTheOthersOrderInvoiceOrShipmentLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await DocumentsAsync(tx, us);
        var shipments = db.Get<IShipmentRepository>();
        var invoices = db.Get<ISalesInvoiceRepository>();

        // A KR shipment or invoice naming US lines finds none of them, so the service refuses them as not found
        (await shipments.LockOrderLinesAsync([d.OrderLine], kr, tx, None)).Should().BeEmpty();
        (await shipments.LockInvoiceLinesAsync([d.InvoiceLine], kr, tx, None)).Should().BeEmpty();
        (await invoices.LockShipmentLinesAsync([d.ShipmentLine], kr, tx, None)).Should().BeEmpty();
        (await invoices.LockOrderLinesAsync([d.OrderLine], kr, tx, None)).Should().BeEmpty();
        (await shipments.FindItemCodesAsync([d.Item], kr, tx, None)).Should().BeEmpty();

        // The lists to import from show the company's own documents only
        (await shipments.FindOpenOrderLinesAsync(null, null, kr, tx, None)).Should().NotContain(l => l.SalesOrderLineId == d.OrderLine);
        (await shipments.FindUnshippedInvoiceLinesAsync(null, null, kr, tx, None))
            .Should().NotContain(l => l.SalesInvoiceLineId == d.InvoiceLine);
        (await shipments.FindUnbilledLinesAsync(d.Customer, "USD", kr, tx, None)).Should().BeEmpty();

        // The US company still takes them
        (await shipments.LockOrderLinesAsync([d.OrderLine], us, tx, None)).Should().ContainSingle();
        (await shipments.LockInvoiceLinesAsync([d.InvoiceLine], us, tx, None)).Should().ContainSingle();
        (await invoices.LockShipmentLinesAsync([d.ShipmentLine], us, tx, None)).Should().ContainSingle();
        (await shipments.FindOpenOrderLinesAsync(d.Customer, null, us, tx, None)).Should().ContainSingle(l => l.SalesOrderLineId == d.OrderLine);
        (await shipments.FindUnbilledLinesAsync(d.Customer, "USD", us, tx, None)).Should().ContainSingle();
    }

    [DatabaseFact, Trait("Id", "CORE-100-IT-02")]
    public async Task OneCompany_CannotFindChangeVoidOrDeleteTheOthersShipmentsInvoicesOrAssemblies()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await DocumentsAsync(tx, us);
        var shipments = db.Get<IShipmentRepository>();
        var invoices = db.Get<ISalesInvoiceRepository>();
        var assemblies = db.Get<IAssemblyRepository>();
        var shipment = (await shipments.FindAsync(d.Shipment, false, us, tx, None))!;
        var invoice = (await invoices.FindAsync(d.Invoice, false, us, tx, None))!;

        // Shipment
        (await shipments.FindAsync(d.Shipment, true, kr, tx, None)).Should().BeNull();
        (await shipments.FindLinesAsync(d.Shipment, kr, tx, None)).Should().BeEmpty();
        (await shipments.SearchAsync(new ShipmentSearchQuery(null, null, null, null, null), 500, kr, tx, None))
            .Should().NotContain(s => s.Id == d.Shipment);
        (await shipments.VoidAsync(d.Shipment, shipment.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();

        // Sales invoice
        (await invoices.FindAsync(d.Invoice, true, kr, tx, None)).Should().BeNull();
        (await invoices.FindLinesAsync(d.Invoice, kr, tx, None)).Should().BeEmpty();
        (await invoices.SearchAsync(new SalesInvoiceSearchQuery(null, null, null, null, null), 500, kr, tx, None))
            .Should().NotContain(i => i.Id == d.Invoice);
        (await invoices.VoidAsync(d.Invoice, invoice.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await invoices.DeleteAsync(d.Invoice, invoice.UpdatedAt, kr, tx, None)).Should().BeFalse();

        // Set assembly
        (await assemblies.FindAsync(d.Assembly, kr, tx, None)).Should().BeNull();
        (await assemblies.LockAsync(d.Assembly, kr, tx, None)).Should().BeNull();
        (await assemblies.SearchAsync(new AssemblyFilter(null, null, null, null, 500), kr, tx, None)).Should().NotContain(a => a.Id == d.Assembly);
        await assemblies.VoidAsync(d.Assembly, "t", kr, tx, None);

        // PDA issue: the KR company does not find the US document numbers
        (await shipments.FindPdaOrderAsync(SoNo, d.Item, kr, tx, None)).Should().BeNull();
        (await shipments.FindPdaInvoiceAsync(DnNo, d.Item, kr, tx, None)).Should().BeNull();
        (await shipments.FindPdaOrderAsync(SoNo, d.Item, us, tx, None))!.ItemCd.Should().Be("ISO-SD-ITEM");
        (await shipments.FindPdaInvoiceAsync(DnNo, d.Item, us, tx, None))!.HasOpenLine.Should().BeTrue();

        // The US rows are as they were
        (await shipments.FindAsync(d.Shipment, false, us, tx, None))!.Status.Should().Be("OP");
        (await invoices.FindAsync(d.Invoice, false, us, tx, None))!.Status.Should().Be("OP");
        (await assemblies.FindAsync(d.Assembly, us, tx, None))!.Status.Should().Be("OP");
    }

    [DatabaseFact, Trait("Id", "CORE-100-IT-03")]
    public async Task BothCompanies_NumberTheirDocumentsFromOne_AndKeepMovementsOfTheSameNumberApart()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var month = new DateOnly(2031, 5, 15);
        var usNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(us));
        var krNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(kr));

        foreach (var format in new[] { DocumentNumberFormat.Shipment, DocumentNumberFormat.SalesInvoice, DocumentNumberFormat.Assembly })
        {
            var usFirst = await usNumbers.NextAsync(format, month, "t", tx, None);
            var krFirst = await krNumbers.NextAsync(format, month, "t", tx, None);
            var krSecond = await krNumbers.NextAsync(format, month, "t", tx, None);
            krFirst.Should().Be(usFirst, format.ToString()).And.EndWith("1");
            krSecond.Should().NotBe(krFirst);
        }

        // Both companies have a shipment and an assembly with the same number; each finds its own stock movements only
        var u = await DocumentsAsync(tx, us);
        var k = await DocumentsAsync(tx, kr);
        (await db.Get<IShipmentRepository>().FindOpenMovementIdsAsync([ShipNo], [1], kr, tx, None)).Should().Equal(k.ShipMovement);
        (await db.Get<IShipmentRepository>().FindOpenMovementIdsAsync([ShipNo], [1], us, tx, None)).Should().Equal(u.ShipMovement);
        (await db.Get<IAssemblyRepository>().FindOpenMovementIdsAsync(AssemblyNo, kr, tx, None)).Should().Equal(k.AssemblyMovement);

        // The shipment's lines trace to the company's own sales order line
        (await db.Get<IShipmentRepository>().FindLinesAsync(k.Shipment, kr, tx, None)).Should().ContainSingle()
            .Which.SalesOrderLineId.Should().Be(k.OrderLine);
    }

    private sealed record Documents(
        long Customer, long Item, long OrderLine, long Invoice, long InvoiceLine, long Shipment, long ShipmentLine, long Assembly,
        long ShipMovement, long AssemblyMovement);

    // A customer and an item of the company with an open sales order, a bill-first invoice, a ship-then-bill shipment of the order,
    // a Set assembly, and the stock movements of the shipment and the assembly, numbered the same in every company
    private static Task<Documents> DocumentsAsync(IDbTransaction tx, long companyId) =>
        tx.Connection!.QuerySingleAsync<Documents>(
            """
            WITH c AS (INSERT INTO bc_customer (company_id, c_name, created_by, updated_by)
                       VALUES (@CompanyId, 'ISO SD CUSTOMER', 't', 't') RETURNING id),
                 i AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                       VALUES (@CompanyId, 'ISO-SD-ITEM', 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 t AS (INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by)
                       SELECT @CompanyId, i.id, '*', 't', 't' FROM i RETURNING id),
                 k AS (SELECT w.id AS warehouse_id, loc.id AS location_id, b.id AS place_id, x.id AS tax_id
                       FROM bc_warehouse w
                       JOIN bc_location loc ON loc.warehouse_id = w.id AND loc.location_code = '*'
                       JOIN bc_business_place b ON b.company_id = w.company_id AND b.is_default
                       JOIN bc_tax_code x ON x.company_id = w.company_id AND x.tax_code = 'NONE'
                       WHERE w.company_id = @CompanyId AND w.is_default),
                 o AS (INSERT INTO sd_sales_order (company_id, so_no, status, customer_id, so_dt, currency_code, exchange_rate, billing_flow,
                                                   business_place_id, created_by, updated_by)
                       SELECT @CompanyId, @SoNo, 'SO', c.id, @Day, 'USD', 1, 'SHIP_THEN_BILL', k.place_id, 't', 't' FROM c, k RETURNING id),
                 ol AS (INSERT INTO sd_sales_order_line (company_id, sales_order_id, seq, item_id, so_qty, so_prc, so_amt, tax_code_id, dn_qty,
                                                         ship_qty, created_by, updated_by)
                        SELECT @CompanyId, o.id, 1, i.id, 5, 2, 10, k.tax_id, 0, 0, 't', 't' FROM o, i, k RETURNING id),
                 d AS (INSERT INTO sd_sales_invoice (company_id, dn_no, type, status, customer_id, dn_dt, warehouse_id, currency_code,
                                                     exchange_rate, business_place_id, billing_flow, tot_dn_amt, bal_amt, created_by, updated_by)
                       SELECT @CompanyId, @DnNo, 'IV', 'OP', c.id, @Day, k.warehouse_id, 'USD', 1, k.place_id, 'BILL_THEN_SHIP', 6, 6, 't', 't'
                       FROM c, k RETURNING id),
                 dl AS (INSERT INTO sd_sales_invoice_line (company_id, sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, warehouse_id,
                                                           location_id, lot_id, tax_code_id, created_by, updated_by)
                        SELECT @CompanyId, d.id, 1, i.id, 3, 2, 6, k.warehouse_id, k.location_id, t.id, k.tax_id, 't', 't'
                        FROM d, i, k, t RETURNING id),
                 s AS (INSERT INTO sd_shipment (company_id, ship_no, status, billing_flow, customer_id, sales_order_id, ship_dt, warehouse_id,
                                                currency_code, exchange_rate, business_place_id, created_by, updated_by)
                       SELECT @CompanyId, @ShipNo, 'OP', 'SHIP_THEN_BILL', c.id, o.id, @Day, k.warehouse_id, 'USD', 1, k.place_id, 't', 't'
                       FROM c, o, k RETURNING id),
                 sl AS (INSERT INTO sd_shipment_line (company_id, shipment_id, seq, item_id, warehouse_id, location_id, lot_id, ship_qty,
                                                      ship_prc, tax_code_id, sales_order_line_id, created_by, updated_by)
                        SELECT @CompanyId, s.id, 1, i.id, k.warehouse_id, k.location_id, t.id, 2, 2, k.tax_id, ol.id, 't', 't'
                        FROM s, i, k, t, ol RETURNING id),
                 a AS (INSERT INTO mm_assembly (company_id, assembly_no, assembly_kind, assembly_dt, set_item_id, qty, warehouse_id, location_id,
                                                created_by, updated_by)
                       SELECT @CompanyId, @AssemblyNo, 'ASSEMBLE', @Day, i.id, 1, k.warehouse_id, k.location_id, 't', 't' FROM i, k RETURNING id),
                 m AS (INSERT INTO mm_goods_movement (company_id, document_no, document_dt, mov_type, item_id, qty, prc, amount, warehouse_id,
                                                      lot_id, location_id, ref_key, ref_seq, created_by, updated_by)
                       SELECT @CompanyId, r.no, @Day, r.mov_type, i.id, r.qty, 2, 2 * r.qty, k.warehouse_id, t.id, k.location_id, r.no, 1, 't', 't'
                       FROM i, k, t, (VALUES (@ShipNo, 'DN', -2), (@AssemblyNo, 'AS', 1)) r(no, mov_type, qty)
                       RETURNING id, ref_key)
            SELECT (SELECT id FROM c) AS customer, (SELECT id FROM i) AS item, (SELECT id FROM ol) AS order_line, (SELECT id FROM d) AS invoice,
                   (SELECT id FROM dl) AS invoice_line, (SELECT id FROM s) AS shipment, (SELECT id FROM sl) AS shipment_line,
                   (SELECT id FROM a) AS assembly, (SELECT id FROM m WHERE ref_key = @ShipNo) AS ship_movement,
                   (SELECT id FROM m WHERE ref_key = @AssemblyNo) AS assembly_movement
            """,
            new { CompanyId = companyId, SoNo, DnNo, ShipNo, AssemblyNo, Day },
            tx);

    // The fixture company and a second one with its basic data; the transaction rolls both back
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
