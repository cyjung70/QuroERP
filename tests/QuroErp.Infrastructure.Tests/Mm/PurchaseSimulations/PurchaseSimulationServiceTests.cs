using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Application.Mm.PurchaseSimulations;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Mm;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm.PurchaseSimulations;

/// <summary>Own schema for purchase simulation tests: the service commits, so its rows must not reach other test classes.</summary>
[CollectionDefinition(Name)]
public sealed class PurchaseSimulationSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "PurchaseSimulationSchema";
}

/// <summary>
/// PurchaseSimulationService with the Dapper repositories on real PostgreSQL (MM-UC-002, MM-TS-010). Today is fixed; each test
/// makes its own items, under a code prefix of its own, and its own vendor.
/// </summary>
[Collection(PurchaseSimulationSchemaDefinition.Name)]
public partial class PurchaseSimulationServiceTests(AuthSchemaFixture db)
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private static readonly CancellationToken None = CancellationToken.None;

    private PurchaseOrderService Orders => new(
        db.Get<IPurchaseOrderRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IBusinessPlaceRepository>(), new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        db.Get<IWarehouseRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company,
        new PurchaseRequestLinks(db.Get<IPurchaseRequestRepository>(), db.Company));

    private PurchaseSimulationService Service => new(
        db.Get<IPurchaseSimulationRepository>(), db.Get<IPurchaseOrderRepository>(), Orders, db.Get<ILocalizationRepository>(),
        new PurchaseSimulationDocument(new ExcelWriter()), new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company);

    [DatabaseFact, Trait("Id", "MM-UT-501"), Trait("Id", "MM-UT-502"), Trait("Id", "MM-UT-503"), Trait("Id", "MM-UT-504"),
     Trait("Id", "MM-UT-505"), Trait("Id", "MM-UT-506"), Trait("Id", "MM-TS-010")]
    public async Task Sources_CountSalesOpenOrdersAndStock_OfStockItemsWithAReorderPoint()
    {
        var m = await MastersAsync();
        var item = await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        await ItemAsync(m, "B", rop: 0m, onhand: 0m);
        await ItemAsync(m, "C", rop: 5m, onhand: 0m, type: "SERVICE");
        await ItemAsync(m, "D", rop: 5m, onhand: 0m, type: "KIT");
        var unused = await ItemAsync(m, "E", rop: 5m, onhand: 1m, validFlag: "N");
        await InvoiceAsync(m, item, "IV", "OP", new(2026, 10, 5), 2m);
        await InvoiceAsync(m, item, "IV", "CL", new(2026, 11, 5), 3m);
        await InvoiceAsync(m, item, "CM", "OP", new(2026, 12, 1), -1m);
        await InvoiceAsync(m, item, "IV", "VO", new(2026, 12, 2), 50m);
        await SalesOrderAsync(m, item, "SO", soQty: 5m, shipQty: 1m);
        await SalesOrderAsync(m, item, "CL", soQty: 9m, shipQty: 0m);
        var open = await PurchaseOrderAsync(m, item, 6m, PoStatusCode.Approved);
        await ReceiveAsync(m, open, 2m);
        await PurchaseOrderAsync(m, item, 7m, PoStatusCode.Cancelled);

        var rows = await Service.SourcesAsync(new(null, m.Key.ToLowerInvariant(), null, 10m), None);
        var notInUse = await Service.SourcesAsync(new(null, m.Key, "N", null), None);
        var all = await Service.SourcesAsync(new(m.Class, m.Key, "ALL", null), None);

        rows.Should().ContainSingle().Which.Should().Be(new PurchaseSimulationSourceDto(
            item, m.Key + "A", "Bolt", m.Class, 2m, 3m, -1m, 4m, 4m, 4m, 10m, 11m, 4m, 4m, 7m, 7m));
        notInUse.Select(r => r.ItemId).Should().Equal(unused);
        all.Select(r => r.ItemId).Should().Equal(item, unused);
    }

    [DatabaseFact, Trait("Id", "MM-UC-002-T01"), Trait("Id", "MM-UT-508"), Trait("Id", "MM-TS-010")]
    public async Task PurchaseOrder_HasOnlyTheChosenLines_AsOneDraft_WithGroupOrStandardPrices()
    {
        var m = await MastersAsync();
        var grouped = await ItemAsync(m, "A", rop: 10m, onhand: 0m, standard: 9m, groupPrice: 7m);
        var standard = await ItemAsync(m, "B", rop: 10m, onhand: 0m, standard: 5m);
        await ItemAsync(m, "C", rop: 10m, onhand: 0m, standard: 3m);

        var created = await Service.CreatePurchaseOrderAsync(new(m.Vendor, [new(grouped, 4m), new(standard, 3m)]), "kim", None);

        PoNumber().IsMatch(created.PoNo).Should().BeTrue(created.PoNo);
        var po = await Orders.GetAsync(created.Id, None);
        (po.Status, po.VendorId, po.PoDt, po.PoNo).Should().Be((PoStatusCode.Draft, m.Vendor, Today, created.PoNo));
        po.Lines.Select(l => (l.ItemId, l.PoQty, l.PoPrc)).Should().Equal((grouped, 4m, 7m), (standard, 3m, 5m));
        (await Service.SourcesAsync(new(null, m.Key, null, null), None)).Select(r => r.OpenPoQty).Should().Equal(4m, 3m, 0m);
    }

    [DatabaseFact, Trait("Id", "MM-UC-002-T03"), Trait("Id", "MM-UT-507"), Trait("Id", "MM-UT-508")]
    public async Task PurchaseOrder_ThatFailsOnALine_OrWithoutVendor_SavesNothing()
    {
        var m = await MastersAsync();
        var priced = await ItemAsync(m, "A", rop: 10m, onhand: 0m, standard: 5m);
        var unpriced = await ItemAsync(m, "B", rop: 10m, onhand: 0m);

        var noPrice = () => Service.CreatePurchaseOrderAsync(new(m.Vendor, [new(priced, 1m), new(unpriced, 1m)]), "kim", None);
        var zero = () => Service.CreatePurchaseOrderAsync(new(m.Vendor, [new(priced, 0m)]), "kim", None);
        var noVendor = () => Service.CreatePurchaseOrderAsync(new(null, [new(priced, 1m)]), "kim", None);
        var noLines = () => Service.CreatePurchaseOrderAsync(new(m.Vendor, []), "kim", None);
        var unknownVendor = () => Service.CreatePurchaseOrderAsync(new(999_999_999, [new(priced, 1m)]), "kim", None);

        (await noPrice.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PoEntryRules.PriceCode);
        (await zero.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-507");
        (await noVendor.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-005");
        (await noLines.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-005");
        (await unknownVendor.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-006");
        (await Orders.SearchAsync(new(null, m.Vendor, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "MM-UC-002-T02"), Trait("Id", "MM-UT-510")]
    public async Task Save_StoresTheCalculatedRowsAndOrderQuantities_WithAPsNumber_AndChangesNoStock()
    {
        var m = await MastersAsync();
        var a = await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        var b = await ItemAsync(m, "B", rop: 3m, onhand: 1m);
        await InvoiceAsync(m, a, "IV", "OP", new(2026, 11, 5), 3m);
        await SalesOrderAsync(m, a, "SO", soQty: 2m, shipQty: 0m);

        var saved = await Service.CreateAsync(new(20m, "  first run ", [new(b, null), new(a, 9m)]), "kim", None);

        PsNumber().IsMatch(saved.PsNo).Should().BeTrue(saved.PsNo);
        (saved.PsDt, saved.Remarks, saved.CreatedBy).Should().Be((Today, "first run", "kim"));
        saved.Lines.Select(l => (l.Seq, l.ItemId, l.M1Qty, l.SalesTotalQty, l.OpenSoQty, l.RopQty, l.OnhandQty, l.EstimatedPoQty, l.OrderQty))
            .Should().Equal((1, b, 0m, 0m, 0m, 4m, 1m, 3m, 3m), (2, a, 3m, 3m, 2m, 12m, 4m, 10m, 9m));
        (await OnhandAsync(a)).Should().Be(4m);
        (await Orders.SearchAsync(new(null, m.Vendor, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "MM-UC-002-T03"), Trait("Id", "MM-UT-510")]
    public async Task Save_WithAnItemThatIsNotASimulationItem_OrANegativeQuantity_SavesNothing()
    {
        var m = await MastersAsync();
        var a = await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        var service = await ItemAsync(m, "S", rop: 10m, onhand: 0m, type: "SERVICE");
        var remarks = "fail " + m.Key;

        var notTarget = () => Service.CreateAsync(new(null, remarks, [new(a, null), new(service, 1m)]), "kim", None);
        var negative = () => Service.CreateAsync(new(null, remarks, [new(a, -1m)]), "kim", None);
        var empty = () => Service.CreateAsync(new(null, remarks, []), "kim", None);

        (await notTarget.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-006");
        (await negative.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-507");
        (await empty.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-005");
        (await Service.SearchAsync(new(null, null, null, remarks), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "MM-UT-511")]
    public async Task Find_ByNumberDatesAndRemarks_AndOpen_ShowsTheSavedValuesWithoutCalculatingAgain()
    {
        var m = await MastersAsync();
        var a = await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        var saved = await Service.CreateAsync(new(null, "Weekly " + m.Key, [new(a, null)]), "kim", None);
        await SetOnhandAsync(a, 100m);

        var byNo = await Service.SearchAsync(new(saved.PsNo.ToLowerInvariant(), Today, Today, null), None);
        var byRemarks = await Service.SearchAsync(new(null, null, null, "weekly " + m.Key.ToLowerInvariant()), None);
        var otherDay = await Service.SearchAsync(new(saved.PsNo, Today.AddDays(1), null, null), None);
        var opened = await Service.GetAsync(saved.Id, None);

        byNo.Should().ContainSingle().Which.Should().Be(new PurchaseSimulationSummaryDto(saved.Id, saved.PsNo, Today, "Weekly " + m.Key, 1, saved.UpdatedAt));
        byRemarks.Select(s => s.Id).Should().Equal(saved.Id);
        otherDay.Should().BeEmpty();
        opened.Lines.Single().Should().Be(saved.Lines.Single());
        (opened.Lines.Single().OnhandQty, opened.Lines.Single().EstimatedPoQty).Should().Be((4m, 6m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-512")]
    public async Task Change_RemarksAndOrderQuantities_DeletesLeftOutLines_AndKeepsCalculatedValues()
    {
        var m = await MastersAsync();
        var a = await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        var b = await ItemAsync(m, "B", rop: 5m, onhand: 0m);
        var saved = await Service.CreateAsync(new(null, "draft", [new(a, null), new(b, null)]), "kim", None);
        var first = saved.Lines[0];

        var changed = await Service.UpdateAsync(saved.Id, new("final", [new(first.Id, 2m)], saved.UpdatedAt), "lee", None);

        (changed.Remarks, changed.UpdatedBy, changed.PsNo).Should().Be(("final", "lee", saved.PsNo));
        changed.Lines.Should().ContainSingle().Which.Should().Be(first with { OrderQty = 2m });
        changed.UpdatedAt.Should().NotBe(saved.UpdatedAt);
    }

    [DatabaseFact, Trait("Id", "MM-UT-512")]
    public async Task Change_OrDelete_AfterAnotherUserSaved_Is409_AndBadLinesAre422()
    {
        var m = await MastersAsync();
        var a = await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        var saved = await Service.CreateAsync(new(null, null, [new(a, null)]), "kim", None);
        var other = await Service.CreateAsync(new(null, null, [new(a, null)]), "kim", None);
        var line = saved.Lines.Single();
        var changed = await Service.UpdateAsync(saved.Id, new("by lee", [new(line.Id, 1m)], saved.UpdatedAt), "lee", None);

        var stale = () => Service.UpdateAsync(saved.Id, new("by kim", [new(line.Id, 3m)], saved.UpdatedAt), "kim", None);
        var staleDelete = () => Service.DeleteAsync(saved.Id, saved.UpdatedAt, None);
        var negative = () => Service.UpdateAsync(saved.Id, new(null, [new(line.Id, -1m)], changed.UpdatedAt), "kim", None);
        var foreignLine = () => Service.UpdateAsync(saved.Id, new(null, [new(other.Lines.Single().Id, 1m)], changed.UpdatedAt), "kim", None);

        await stale.Should().ThrowAsync<ConcurrencyException>();
        await staleDelete.Should().ThrowAsync<ConcurrencyException>();
        (await negative.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("MM-E-507");
        (await foreignLine.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-006");
        (await Service.GetAsync(saved.Id, None)).Should().BeEquivalentTo(changed);

        await Service.DeleteAsync(saved.Id, changed.UpdatedAt, None);
        var gone = () => Service.GetAsync(saved.Id, None);
        await gone.Should().ThrowAsync<NotFoundException>();
        (await Service.GetAsync(other.Id, None)).Lines.Should().ContainSingle();
    }

    [DatabaseFact, Trait("Id", "MM-UT-513")]
    public async Task PurchaseOrder_FromAnOpenedSimulation_UsesItsOrderQuantities_AndLeavesItUnchanged()
    {
        var m = await MastersAsync();
        var a = await ItemAsync(m, "A", rop: 10m, onhand: 4m, standard: 2m);
        var b = await ItemAsync(m, "B", rop: 5m, onhand: 0m, standard: 3m);
        var saved = await Service.CreateAsync(new(null, null, [new(a, 8m), new(b, 0m)]), "kim", None);
        var opened = await Service.GetAsync(saved.Id, None);

        var chosen = opened.Lines.Where(l => l.OrderQty > 0).Select(l => new SimulationOrderLineRequest(l.ItemId, l.OrderQty)).ToList();
        var created = await Service.CreatePurchaseOrderAsync(new(m.Vendor, chosen), "kim", None);
        var withZero = () => Service.CreatePurchaseOrderAsync(
            new(m.Vendor, [.. opened.Lines.Select(l => new SimulationOrderLineRequest(l.ItemId, l.OrderQty))]), "kim", None);

        (await Orders.GetAsync(created.Id, None)).Lines.Select(l => (l.ItemId, l.PoQty, l.PoPrc)).Should().Equal((a, 8m, 2m));
        (await withZero.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(2);
        (await Service.GetAsync(saved.Id, None)).Should().BeEquivalentTo(opened);
    }

    [DatabaseFact, Trait("Id", "MM-UT-509")]
    public async Task Export_HasTheRowsWithARecommendedQuantity_InTheRequestLanguage()
    {
        var m = await MastersAsync();
        await ItemAsync(m, "A", rop: 10m, onhand: 4m);
        await ItemAsync(m, "B", rop: 10m, onhand: 10m);

        var file = await Service.ExportAsync(new(null, m.Key, null, null), new CultureInfo("en"), None);

        file.FileName.Should().Be("purchase-simulation.xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var rows = workbook.Worksheets.Single().RowsUsed().ToList();
        rows[0].Cells().Select(c => c.GetString()).Should().StartWith(["Item Code", "Item Name", "M-2"]).And.EndWith("Estimated PO");
        rows.Skip(1).Select(r => (r.Cell(1).GetString(), r.Cell(13).GetValue<decimal>())).Should().Equal((m.Key + "A", 6m));
    }

    private sealed record Masters(string Key, string Class, long Vendor, string VendorPrice, long Customer, long Warehouse, long Tax, long Place);

    // A vendor with a price group and a tax code, a customer and the default warehouse; Key is the item code prefix of the test
    private async Task<Masters> MastersAsync()
    {
        var key = "PS" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Vendor, long Customer, long Warehouse, long Tax, long Place)>(
            """
            WITH v AS (INSERT INTO bc_vendor (v_name, currency_code, tax_code_id, vendor_price, created_by, updated_by)
                       VALUES ('Vendor ' || @Key, 'USD', (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), 'G' || @Key, 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, created_by, updated_by) VALUES ('Customer ' || @Key, 't', 't') RETURNING id)
            SELECT (SELECT id FROM v), (SELECT id FROM c), (SELECT min(id) FROM bc_warehouse WHERE use_yn),
                   (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), (SELECT id FROM bc_business_place WHERE is_default)
            """,
            new { Key = key });
        return new Masters(key, "C" + key, ids.Vendor, "G" + key, ids.Customer, ids.Warehouse, ids.Tax, ids.Place);
    }

    private async Task<long> ItemAsync(
        Masters m, string suffix, decimal rop, decimal onhand, string type = "INVENTORY", string validFlag = "Y", decimal? standard = null,
        decimal? groupPrice = null)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var id = await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO bc_item (item_cd, item_name, type, class, valid_flag, reorder_point, onhand_qty, usd_prc, created_by, updated_by)
            VALUES (@Code, 'Bolt', @Type, @Class, @ValidFlag, @Rop, @Onhand, @Standard, 't', 't')
            RETURNING id
            """,
            new { Code = m.Key + suffix, Type = type, m.Class, ValidFlag = validFlag, Rop = rop, Onhand = onhand, Standard = standard });
        await connection.ExecuteAsync(StarKeys.Ensure(m.Warehouse.ToString(CultureInfo.InvariantCulture), id.ToString(CultureInfo.InvariantCulture)));
        if (groupPrice is not null)
        {
            await connection.ExecuteAsync(
                "INSERT INTO bc_purchase_price (vendor_price, item_id, purchase_prc, created_by, updated_by) VALUES (@Group, @Id, @Price, 't', 't')",
                new { Group = m.VendorPrice, Id = id, Price = groupPrice });
        }
        return id;
    }

    private async Task InvoiceAsync(Masters m, long item, string type, string status, DateOnly dnDt, decimal qty)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            $"""
            WITH d AS (INSERT INTO sd_sales_invoice (dn_no, type, status, customer_id, dn_dt, warehouse_id, currency_code, exchange_rate,
                                                     business_place_id, tot_dn_amt, bal_amt, created_by, updated_by)
                       VALUES ('DN' || @Key, @Type, @Status, @Customer, @DnDt, @Warehouse, 'USD', 1, @Place, 0, 0, 't', 't') RETURNING id)
            INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, warehouse_id, location_id, lot_id,
                                               tax_code_id, created_by, updated_by)
            SELECT d.id, 1, @Item, @Qty, 1, @Qty, @Warehouse, {StarKeys.Location("@Warehouse")}, {StarKeys.Lot("@Item")}, @Tax, 't', 't' FROM d
            """,
            new
            {
                Key = Guid.NewGuid().ToString("N")[..10],
                Type = type,
                Status = status,
                m.Customer,
                DnDt = dnDt,
                m.Warehouse,
                m.Place,
                Item = item,
                Qty = qty,
                m.Tax,
            });
    }

    private async Task SalesOrderAsync(Masters m, long item, string status, decimal soQty, decimal shipQty)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            WITH o AS (INSERT INTO sd_sales_order (so_no, status, customer_id, so_dt, currency_code, exchange_rate, business_place_id,
                                                   created_by, updated_by)
                       VALUES ('SO' || @Key, @Status, @Customer, @Today, 'USD', 1, @Place, 't', 't') RETURNING id)
            INSERT INTO sd_sales_order_line (sales_order_id, seq, item_id, so_qty, so_prc, so_amt, tax_code_id, dn_qty, ship_qty, created_by,
                                             updated_by)
            SELECT o.id, 1, @Item, @SoQty, 1, @SoQty, @Tax, 0, @ShipQty, 't', 't' FROM o
            """,
            new { Key = Guid.NewGuid().ToString("N")[..10], Status = status, m.Customer, Today, m.Place, Item = item, SoQty = soQty, ShipQty = shipQty, m.Tax });
    }

    // A purchase order made the way the screen makes it, then set to the status
    private async Task<long> PurchaseOrderAsync(Masters m, long item, decimal qty, string status)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync("UPDATE bc_item SET usd_prc = coalesce(usd_prc, 1) WHERE id = @Item", new { Item = item });
        var created = await Service.CreatePurchaseOrderAsync(new(m.Vendor, [new(item, qty)]), "t", None);
        await connection.ExecuteAsync("UPDATE mm_purchase_order SET status = @Status WHERE id = @Id", new { Status = status, created.Id });
        return await connection.ExecuteScalarAsync<long>(
            "SELECT id FROM mm_purchase_order_line WHERE purchase_order_id = @Id", new { created.Id });
    }

    private async Task ReceiveAsync(Masters m, long purchaseOrderLineId, decimal qty)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            $"""
            WITH g AS (INSERT INTO mm_goods_receipt (gr_no, warehouse_id, currency_code, exchange_rate, business_place_id, created_by, updated_by)
                       VALUES ('GR' || @Line, @Warehouse, 'USD', 1, @Place, 't', 't') RETURNING id)
            INSERT INTO mm_goods_receipt_line (goods_receipt_id, seq, purchase_order_line_id, gr_qty, warehouse_id, location_id, tax_code_id,
                                               created_by, updated_by)
            SELECT id, 1, @Line, @Qty, @Warehouse, {StarKeys.Location("@Warehouse")}, @Tax, 't', 't' FROM g
            """,
            new { Line = purchaseOrderLineId, Qty = qty, m.Warehouse, m.Place, m.Tax });
    }

    private async Task<decimal> OnhandAsync(long item)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<decimal>("SELECT onhand_qty FROM bc_item WHERE id = @Item", new { Item = item });
    }

    private async Task SetOnhandAsync(long item, decimal qty)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync("UPDATE bc_item SET onhand_qty = @Qty WHERE id = @Item", new { Item = item, Qty = qty });
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => PurchaseSimulationServiceTests.Today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }

    [GeneratedRegex(@"^PO2612\d{6}$")]
    private static partial Regex PoNumber();

    [GeneratedRegex(@"^PS2612\d{10}$")]
    private static partial Regex PsNumber();
}
