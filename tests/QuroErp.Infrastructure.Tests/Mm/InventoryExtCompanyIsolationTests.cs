using System.Data;
using Dapper;
using FluentAssertions;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Labels;
using QuroErp.Application.Mm.Lots;
using QuroErp.Application.Mm.Pallets;
using QuroErp.Application.Mm.StockTransfers;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Labels;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm;

/// <summary>
/// Two companies in one database: stock transfers, Pallets, label formats, label prints and the Lot trace belong to one company.
/// A PDA scan of the other company's Pallet number or Location barcode finds nothing, the other company's Pallets are not moved,
/// split or merged, each company numbers its transfers and Pallets from 1, and a document number used in both companies is traced
/// to the movement's own company (TASK-CORE-098, stock-transfer.md, pallet.md, label-format.md, label-print.md, pda-move.md,
/// lot-trace.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class InventoryExtCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string PalletNo = "ISO-PL-1";
    private const string DocNo = "ISO-GR-1";

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 20);

    [DatabaseFact, Trait("Id", "CORE-098-IT-01")]
    public async Task OneCompany_CannotScanMoveSplitOrMergeTheOthersPalletsOrScanItsLocations()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsStockAsync(tx, us);
        var transfers = db.Get<IStockTransferRepository>();
        var pallets = db.Get<IPalletRepository>();

        // The US company scans and finds its own Pallet and Location
        (await transfers.FindScannedPalletAsync(PalletNo, us, tx, None)).Should().NotBeNull();
        (await transfers.FindScannedLocationAsync("MAIN", "ISO-A1", us, tx, None))!.LocationId.Should().Be(d.Shelf);

        // The KR company finds none of them
        (await transfers.FindScannedPalletAsync(PalletNo, kr, tx, None)).Should().BeNull();
        (await transfers.FindScannedLocationAsync("MAIN", "ISO-A1", kr, tx, None)).Should().BeNull();
        (await transfers.FindScannedLocationAsync("MAIN", "*", kr, tx, None))!.WarehouseId.Should().NotBe(d.Warehouse);
        (await transfers.FindWarehousesAsync([d.Warehouse], kr, tx, None)).Should().BeEmpty();
        (await pallets.FindByNoAsync(PalletNo, kr, tx, None)).Should().BeNull();
        (await pallets.FindAsync(d.Pallet, kr, tx, None)).Should().BeNull();
        (await pallets.LockAsync([d.Pallet, d.Other], kr, tx, None)).Should().BeEmpty();
        (await pallets.FindEventsAsync(d.Pallet, kr, tx, None)).Should().BeEmpty();
        (await pallets.SearchAsync(new PalletFilter("ISO-PL", null, null, null, null, null, 50), kr, tx, None)).Should().BeEmpty();

        // and cannot change them
        (await pallets.SplitAsync(d.Pallet, "ISO-PL-9", 1m, Day, "t", kr, tx, None)).Should().Be(0);
        await pallets.MergeAsync(d.Pallet, [d.Other], Day, "t", kr, tx, None);
        await transfers.MovePalletAsync(d.Pallet, d.Warehouse, d.Shelf, Day, "ISO-TR", 1, "t", kr, tx, None);
        await pallets.CloseForDeletedLinesAsync([d.Pallet], Day, "ISO-GR", "t", kr, tx, None);

        var pallet = (await pallets.FindAsync(d.Pallet, us, tx, None))!;
        (pallet.Qty, pallet.Status, pallet.LocationId).Should().Be((10m, "ACTIVE", d.Star));
        (await pallets.FindAsync(d.Other, us, tx, None))!.Qty.Should().Be(4m);
        (await pallets.FindEventsAsync(d.Pallet, us, tx, None)).Select(e => e.EventType).Should().Equal("CREATE");
        (await pallets.SearchAsync(new PalletFilter("ISO-PL", null, null, null, null, null, 50), us, tx, None)).Should().HaveCount(2);
    }

    [DatabaseFact, Trait("Id", "CORE-098-IT-02")]
    public async Task BothCompanies_NumberTheirStockTransfersAndPalletsOfAMonthFromOne()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var month = new DateOnly(2031, 4, 15);
        var usNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(us));
        var krNumbers = new DocumentNumberService(db.Get<IDocumentNumberRepository>(), new FixedCompany(kr));

        foreach (var format in new[] { DocumentNumberFormat.StockTransfer, DocumentNumberFormat.Pallet })
        {
            var usFirst = await usNumbers.NextAsync(format, month, "t", tx, None);
            var krFirst = await krNumbers.NextAsync(format, month, "t", tx, None);
            var usSecond = await usNumbers.NextAsync(format, month, "t", tx, None);
            var krSecond = await krNumbers.NextAsync(format, month, "t", tx, None);

            krFirst.Should().Be(usFirst).And.EndWith("1");
            krSecond.Should().Be(usSecond).And.NotBe(usFirst);
        }
    }

    [DatabaseFact, Trait("Id", "CORE-098-IT-03"), Trait("Rule", "MM-BR-917"), Trait("Rule", "MM-BR-919")]
    public async Task EachCompany_HasItsOwnLabelFormats_TargetsAndPrintHistory()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsStockAsync(tx, us);
        var formats = db.Get<ILabelFormatRepository>();
        var targets = db.Get<ILabelTargetRepository>();
        var prints = db.Get<ILabelPrintRepository>();
        var history = db.Get<ILabelPrintHistoryRepository>();

        // Both companies have a PALLET format; changing the KR one leaves the US one as it was
        var usFormat = (await formats.FindAsync(LabelType.Pallet, us, tx, None))!;
        var krFormat = (await formats.FindAsync(LabelType.Pallet, kr, tx, None))!;
        await formats.UpdateAsync(krFormat with { Dpi = krFormat.Dpi + 100 }, true, "t", kr, tx, None);
        (await formats.FindAsync(LabelType.Pallet, us, tx, None)).Should().BeEquivalentTo(usFormat);
        (await formats.FindAsync(LabelType.Pallet, kr, tx, None))!.Dpi.Should().Be(krFormat.Dpi + 100);
        (await formats.ListAsync(kr, tx, None)).Select(r => r.Format.LabelType).Should().OnlyHaveUniqueItems();
        (await formats.LockAsync([LabelType.Pallet], kr, tx, None)).Should().ContainSingle().Which.Format.Dpi.Should().Be(krFormat.Dpi + 100);

        // Label targets of the US company are not KR targets
        (await targets.FindAsync(LabelType.Pallet, Filter(d.Pallet), kr, tx, None)).Should().BeEmpty();
        (await targets.FindAsync(LabelType.Item, Filter(d.Item), kr, tx, None)).Should().BeEmpty();
        (await targets.FindAsync(LabelType.Lot, Filter(d.Lot), kr, tx, None)).Should().BeEmpty();
        (await targets.FindAsync(LabelType.Location, Filter(d.Shelf), kr, tx, None)).Should().BeEmpty();
        (await targets.FindAsync(LabelType.Pallet, Filter(d.Pallet), us, tx, None)).Should().ContainSingle();
        (await targets.FindAsync(LabelType.Location, Filter(d.Shelf), us, tx, None)).Should().ContainSingle();

        // A US print is in the US history only
        await prints.AddAsync([new LabelPrintRow(LabelType.Pallet, d.Pallet, 1, "PDF", null, "t")], us, tx, None);
        (await history.FindAsync(null, null, LabelType.Pallet, 500, kr, tx, None)).Should().NotContain(h => h.RefId == d.Pallet);
        (await history.FindAsync(null, null, LabelType.Pallet, 500, us, tx, None)).Should().ContainSingle(h => h.RefId == d.Pallet)
            .Which.RefText.Should().Be(PalletNo);
    }

    [DatabaseFact, Trait("Id", "CORE-098-IT-04")]
    public async Task LotTrace_ShowsOnlyTheCompanysLots_AndTracesADocumentNumberToItsOwnCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var d = await UsStockAsync(tx, us);
        await ReceiptAsync(tx, us, d.Warehouse, "ISO US VENDOR");
        await ReceiptAsync(tx, kr, await tx.Connection!.QuerySingleAsync<long>(
            "SELECT id FROM bc_warehouse WHERE company_id = @kr AND is_default", new { kr }, tx), "ISO KR VENDOR");
        var trace = db.Get<ILotTraceRepository>();

        // The US company sees its Lot and its receipt movement, with the US vendor of the receipt that has the same number in KR
        (await trace.FindLotAsync(d.Item, "ISO-LOT", us, tx, None))!.Id.Should().Be(d.Lot);
        (await trace.FindMovementsAsync([d.Lot], us, tx, None)).Should().ContainSingle()
            .Which.Should().Match<LotTraceMovement>(m => m.DocType == "GR" && m.PartyName == "ISO US VENDOR");

        // The KR company sees none of it
        (await trace.FindLotAsync(d.Item, "ISO-LOT", kr, tx, None)).Should().BeNull();
        (await trace.FindLotsAsync([d.Lot], kr, tx, None)).Should().BeEmpty();
        (await trace.FindMovementsAsync([d.Lot], kr, tx, None)).Should().BeEmpty();
        (await trace.FindLinksAsync([d.Lot], kr, tx, None)).Should().BeEmpty();
        (await trace.FindIssuesAsync(new LotTraceIssueSource(DocNo: DocNo), kr, tx, None)).Should().BeEmpty();
    }

    private static LabelTargetFilter Filter(long id) => new(null, null, null, [id], 50);

    private sealed record UsStock(long Item, long Lot, long Warehouse, long Star, long Shelf, long Pallet, long Other);

    // A US item and Lot, the shelf Location ISO-A1 in MAIN, and two ACTIVE Pallets on MAIN '*' (10 with a CREATE event, and 4)
    private static async Task<UsStock> UsStockAsync(IDbTransaction tx, long us) =>
        await tx.Connection!.QuerySingleAsync<UsStock>(
            """
            WITH i AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, lot_managed, created_by, updated_by)
                       VALUES (@us, 'ISO-EXT-ITEM', 'Bolt', 'INVENTORY', true, 't', 't') RETURNING id),
                 lt AS (INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by)
                        SELECT @us, id, 'ISO-LOT', 't', 't' FROM i RETURNING id),
                 w AS (SELECT id FROM bc_warehouse WHERE company_id = @us AND warehouse_code = 'MAIN'),
                 st AS (SELECT l.id FROM bc_location l JOIN w ON w.id = l.warehouse_id WHERE l.location_code = '*'),
                 sh AS (INSERT INTO bc_location (company_id, warehouse_id, location_code, location_name, created_by, updated_by)
                        SELECT @us, id, 'ISO-A1', 'Shelf', 't', 't' FROM w RETURNING id),
                 p AS (INSERT INTO mm_pallet (company_id, pallet_no, item_id, lot_id, warehouse_id, location_id, qty, created_by, updated_by)
                       SELECT @us, @PalletNo, i.id, lt.id, w.id, st.id, 10, 't', 't' FROM i, lt, w, st RETURNING id),
                 o AS (INSERT INTO mm_pallet (company_id, pallet_no, item_id, lot_id, warehouse_id, location_id, qty, created_by, updated_by)
                       SELECT @us, 'ISO-PL-2', i.id, lt.id, w.id, st.id, 4, 't', 't' FROM i, lt, w, st RETURNING id),
                 e AS (INSERT INTO mm_pallet_event (company_id, pallet_id, event_type, event_dt, qty, created_by, updated_by)
                       SELECT @us, id, 'CREATE', @Day, 10, 't', 't' FROM p)
            SELECT (SELECT id FROM i) AS item, (SELECT id FROM lt) AS lot, (SELECT id FROM w) AS warehouse, (SELECT id FROM st) AS star,
                   (SELECT id FROM sh) AS shelf, (SELECT id FROM p) AS pallet, (SELECT id FROM o) AS other
            """,
            new { us, PalletNo, Day },
            tx);

    // A goods receipt numbered ISO-GR-1 of a new vendor in the company; in the US company also its movement of the ISO-LOT Lot
    private static async Task ReceiptAsync(IDbTransaction tx, long companyId, long warehouseId, string vendorName) =>
        await tx.Connection!.ExecuteAsync(
            """
            WITH v AS (INSERT INTO bc_vendor (company_id, v_name, currency_code, created_by, updated_by)
                       VALUES (@CompanyId, @VendorName, 'USD', 't', 't') RETURNING id),
                 b AS (SELECT id FROM bc_business_place WHERE company_id = @CompanyId AND is_default),
                 g AS (INSERT INTO mm_goods_receipt (company_id, gr_no, type, vendor_id, gr_dt, warehouse_id, currency_code, exchange_rate,
                                                     business_place_id, created_by, updated_by)
                       SELECT @CompanyId, @DocNo, 'ITEM', v.id, @Day, @WarehouseId, 'USD', 1, b.id, 't', 't' FROM v, b RETURNING id)
            INSERT INTO mm_goods_movement (company_id, document_no, document_dt, mov_type, item_id, qty, prc, amount, warehouse_id, lot_id,
                                           location_id, ref_key, ref_seq, created_by, updated_by)
            SELECT @CompanyId, @DocNo, @Day, 'GR', l.item_id, 5, 1, 5, @WarehouseId, l.id,
                   (SELECT c.id FROM bc_location c WHERE c.warehouse_id = @WarehouseId AND c.location_code = '*'), @DocNo, 1, 't', 't'
            FROM mm_lot l, g
            WHERE l.company_id = @CompanyId AND l.lot_no = 'ISO-LOT'
            """,
            new { CompanyId = companyId, VendorName = vendorName, WarehouseId = warehouseId, DocNo, Day },
            tx);

    // The fixture company and a second one with its basic data (business place, warehouses, label formats); the transaction rolls
    // both back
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
