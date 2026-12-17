using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Confirm;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Mm.GoodsReceipts;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Pallets;
using QuroErp.Application.Mm.SupplierInvoices;
using QuroErp.Application.Mm.VendorReturns;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Contracts.Mm.VendorReturns;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.SupplierInvoices;
using QuroErp.Domain.Mm.VendorReturns;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Validation;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.VendorReturns;

/// <summary>Own schema for vendor return tests: the services commit and change the negative stock mode.</summary>
[CollectionDefinition(Name)]
public sealed class VendorReturnSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "VendorReturnSchema";
}

/// <summary>
/// VendorReturnService with the Dapper repositories, the goods receipt, supplier invoice and inventory services on real PostgreSQL
/// (MM-UC-033). Without a company the base currency is USD. Receipts are dated <see cref="GrDt"/> at 100 with 10% VAT, invoices
/// <see cref="InvoiceDt"/> and today is <see cref="Today"/>; each test makes its own vendor and items.
/// </summary>
[Collection(VendorReturnSchemaDefinition.Name)]
public partial class VendorReturnServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly GrDt = new(2026, 11, 4);
    private static readonly DateOnly InvoiceDt = new(2026, 11, 20);
    private static readonly DateOnly ReturnDt = new(2026, 11, 22);
    private static readonly DateOnly Today = new(2026, 11, 25);

    private VendorReturnService Service => new(
        db.Get<IVendorReturnRepository>(), db.Get<ISupplierInvoiceRepository>(), db.Get<ITaxRepository>(),
        new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(), Inventory,
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company,
        db.Publisher(), db.Get<IDocumentConfirmRepository>());

    private SupplierInvoiceService Invoices => new(
        db.Get<ISupplierInvoiceRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IExchangeRateRepository>(), db.Get<IBusinessPlaceRepository>(), Inventory,
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.CodeExistence(), db.Get<IDocumentConfirmRepository>());

    private GoodsReceiptService Receipts => new(
        db.Get<IGoodsReceiptRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IExchangeRateRepository>(), db.Get<IBusinessPlaceRepository>(),
        db.Get<IWarehouseRepository>(), db.Get<IPalletRepository>(), Inventory, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.CodeExistence(), db.Get<IDocumentConfirmRepository>());

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    [DatabaseFact, Trait("Id", "MM-UC-033-T01"), Trait("Id", "MM-UT-782"), Trait("Id", "MM-UT-785"), Trait("Id", "MM-UT-786"),
     Trait("Id", "MM-UT-783"), Trait("Rule", "MM-BR-601"), Trait("Rule", "MM-BR-607")]
    public async Task BeforeInvoicing_TheReturnMakesNoDebitMemo_AndTheUninvoicedQtyFalls()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m), (m.Service, 1m));

        var returnable = await Service.ReturnableLinesAsync(gr.Id, None);
        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);
        var saved = await Service.GetAsync(created.VendorReturnId, None);

        returnable.Select(l => (l.GoodsReceiptLineId, l.ReturnableQty, l.UninvoicedQty)).Should().Equal((gr.Lines[0].Id, 10m, 10m));
        ReturnNumber().IsMatch(created.ReturnNo).Should().BeTrue(created.ReturnNo);
        (created.DebitMemoId, created.DebitMemoNo, saved.DebitMemo).Should().Be(((long?)null, (string?)null, (VendorReturnDebitMemoDto?)null));
        (saved.Status, saved.GrNo, saved.VendorId, saved.ReturnDt).Should().Be((VendorReturnStatus.Open, gr.GrNo, m.Vendor, ReturnDt));
        saved.Lines.Select(l => (l.Seq, l.GoodsReceiptLineId, l.WarehouseCode, l.LotNo, l.ReturnQty, l.DebitQty, l.CostPrc))
            .Should().Equal((1, gr.Lines[0].Id, gr.Lines[0].WarehouseCode, "*", 4m, 0m, 100m));
        (await MovementsAsync(created.ReturnNo)).Should().Equal(("VR", 1, -4m, -400m, ReturnDt, false));
        (await StockAsync(m.Item)).Should().Be((6m, 600m));
        var line = (await Receipts.GetAsync(gr.Id, None)).Lines[0];
        (line.ReturnedQty, line.InvoicedQty).Should().Be((4m, 0m));
        (await Service.ReturnableLinesAsync(gr.Id, None)).Single().Should().Match<ReturnableLineDto>(l => l.ReturnableQty == 6m && l.UninvoicedQty == 6m);
        (await Service.SearchAsync(new(m.Vendor, ReturnDt, ReturnDt, "OP"), None))
            .Should().ContainSingle(s => s.VendorReturnId == created.VendorReturnId && s.GrNo == gr.GrNo && s.DebitMemoNo == null);
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T02"), Trait("Id", "MM-UT-787"), Trait("Id", "MM-UT-758"), Trait("Id", "MM-UT-761"),
     Trait("Id", "MM-UT-753"), Trait("Rule", "MM-BR-005")]
    public async Task AfterInvoicing_TheReturnMakesANegativeDebitMemo_AndUndoesItsPriceVariance()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await InvoiceAsync(m, "inv", InvoiceDt, (gr.Lines[0], 10m, 110m));

        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);
        var saved = await Service.GetAsync(created.VendorReturnId, None);
        var memo = await Invoices.GetAsync(created.DebitMemoId!.Value, None);

        InvoiceNumber().IsMatch(created.DebitMemoNo!).Should().BeTrue(created.DebitMemoNo);
        saved.Lines.Single().DebitQty.Should().Be(4m);
        saved.DebitMemo.Should().Be(new VendorReturnDebitMemoDto(memo.Id, memo.InvoiceNo, SupplierInvoiceStatus.Open, -484m, -484m));
        (memo.Type, memo.Status, memo.RefNo, memo.InvoiceDt, memo.DueDt, memo.VendorReturnId)
            .Should().Be((SupplierInvoiceType.DebitMemo, SupplierInvoiceStatus.Open, created.ReturnNo, ReturnDt, ReturnDt, (long?)created.VendorReturnId));
        (memo.SupplyAmt, memo.TaxAmt, memo.TotAmt, memo.TotBaseAmt, memo.BalAmt).Should().Be((-440m, -44m, -484m, -484m, -484m));
        memo.Lines.Select(l => (l.GoodsReceiptLineId, l.Qty, l.Prc, l.PvAmt)).Should().Equal(((long?)gr.Lines[0].Id, -4m, 110m, -40m));
        (await MovementsAsync(created.DebitMemoNo!)).Should().Equal(("PV", 1, 0m, -40m, ReturnDt, false));
        // 1000 received + 100 price variance − 400 returned at the receipt cost − 40 variance undone
        (await StockAsync(m.Item)).Should().Be((6m, 660m));
        var line = (await Receipts.GetAsync(gr.Id, None)).Lines[0];
        (line.ReturnedQty, line.InvoicedQty).Should().Be((4m, 6m));
        (await Invoices.SearchAsync(new(null, m.Vendor, null, null, "DM", null), None)).Should().ContainSingle(s => s.Id == memo.Id);
        (await Service.SearchAsync(new(m.Vendor), None)).Single().DebitMemoNo.Should().Be(memo.InvoiceNo);
    }

    [DatabaseFact, Trait("Id", "BC-UT-553"), Trait("Rule", "BC-BR-553"), Trait("Rule", "BC-BR-544")]
    public async Task TheDebitMemoOfAVatIncludedInvoice_IsVatIncluded_AndTakesTheVatOutOfItsAmounts()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await InvoiceAsync(m, "inv", InvoiceDt, (gr.Lines[0], 10m, 110m));
        await ExecuteAsync("UPDATE mm_supplier_invoice SET tax_included = true WHERE vendor_id = @Id", m.Vendor);

        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);
        var memo = await Invoices.GetAsync(created.DebitMemoId!.Value, None);

        (memo.TaxIncluded, memo.SupplyAmt, memo.TaxAmt, memo.TotAmt).Should().Be((true, -400m, -40m, -440m));
        // Without VAT the invoice price is the receipt price, so there is no price variance
        memo.Lines.Select(l => (l.Prc, l.SupplyAmt, l.TaxAmt, l.PvAmt)).Should().Equal((110m, -400m, -40m, 0m));
    }

    [DatabaseFact, Trait("Id", "BC-UT-556"), Trait("Rule", "BC-BR-556")]
    public async Task AReturnOfInvoicesWithAndWithoutVat_Is400BcE556_AndSavesNothing()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 4m));
        await InvoiceAsync(m, "old", InvoiceDt, (gr.Lines[0], 2m, 100m));
        var included = await InvoiceAsync(m, "new", InvoiceDt.AddDays(1), (gr.Lines[0], 2m, 100m));
        await ExecuteAsync("UPDATE mm_supplier_invoice SET tax_included = true WHERE id = @Id", included.Id);

        var create = () => Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);

        (await create.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("BC-E-556");
        (await Service.SearchAsync(new(m.Vendor), None)).Should().BeEmpty();
        (await Invoices.SearchAsync(new(null, m.Vendor, null, null, "DM", null), None)).Should().BeEmpty();
        (await StockAsync(m.Item)).Should().Be((4m, 400m));
        (await Receipts.GetAsync(gr.Id, None)).Lines[0].ReturnedQty.Should().Be(0m);
    }

    [DatabaseFact, Trait("Id", "MM-UT-786"), Trait("Id", "MM-UT-787"), Trait("Rule", "MM-BR-753")]
    public async Task APartlyInvoicedLine_TakesTheUninvoicedQtyFirst_AndDebitsTheNewestInvoicesFirst()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await InvoiceAsync(m, "old", InvoiceDt, (gr.Lines[0], 3m, 100m));
        await InvoiceAsync(m, "new", InvoiceDt.AddDays(1), (gr.Lines[0], 4m, 110m));

        // 3 uninvoiced: 6 returned = 3 + Debit 3 from the newest invoice
        var first = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 6m)), "kim", None);
        // 1 left on the newest invoice, then the older one
        var second = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 3m)), "kim", None);

        (await Invoices.GetAsync(first.DebitMemoId!.Value, None)).Lines.Select(l => (l.Qty, l.Prc)).Should().Equal((-3m, 110m));
        (await Invoices.GetAsync(second.DebitMemoId!.Value, None)).Lines.Select(l => (l.Qty, l.Prc)).Should().Equal((-1m, 110m), (-2m, 100m));
        var line = (await Receipts.GetAsync(gr.Id, None)).Lines[0];
        (line.ReturnedQty, line.InvoicedQty).Should().Be((9m, 1m));
        var over = () => Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 2m)), "kim", None);
        (await over.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(1, 1m);
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T03"), Trait("Id", "MM-UT-789"), Trait("Id", "MM-UT-788")]
    public async Task AReturnWhoseDebitMemoAPaymentCleared_CannotBeVoided()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await InvoiceAsync(m, "paid", InvoiceDt, (gr.Lines[0], 10m, 100m));
        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 2m)), "kim", None);
        // A payment clears the negative balance against an invoice (MM-BR-788, MM-BR-953)
        await ExecuteAsync("UPDATE mm_supplier_invoice SET cls_amt = -100, bal_amt = tot_amt + 100, status = 'PA' WHERE id = @Id", created.DebitMemoId!.Value);
        var saved = await Service.GetAsync(created.VendorReturnId, None);

        var voiding = () => Service.VoidAsync(saved.VendorReturnId, saved.UpdatedAt, "kim", None);

        (await voiding.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(VendorReturnRules.VoidCode);
        (await Service.GetAsync(created.VendorReturnId, None)).Status.Should().Be(VendorReturnStatus.Open);
    }

    [DatabaseFact, Trait("Id", "MM-UT-789"), Trait("Id", "MM-UT-601"), Trait("Id", "MM-UT-760"), Trait("Rule", "MM-BR-759")]
    public async Task Void_ReversesTheIssueAndTheDebitMemo_AndGivesTheQtyBack()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await InvoiceAsync(m, "void", InvoiceDt, (gr.Lines[0], 10m, 110m));
        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);
        var saved = await Service.GetAsync(created.VendorReturnId, None);

        var voided = await Service.VoidAsync(saved.VendorReturnId, saved.UpdatedAt, "lee", None);

        (voided.Status, voided.VoidDt, voided.DebitMemo!.Status, voided.DebitMemo.BalAmt).Should().Be((VendorReturnStatus.Void, (DateOnly?)Today, SupplierInvoiceStatus.Void, 0m));
        (await MovementsAsync(created.ReturnNo)).Should().Equal(("VR", 1, -4m, -400m, ReturnDt, false), ("VR", 1, 4m, 400m, Today, true));
        (await MovementsAsync(created.DebitMemoNo!)).Should().Equal(("PV", 1, 0m, -40m, ReturnDt, false), ("PV", 1, 0m, 40m, Today, true));
        (await StockAsync(m.Item)).Should().Be((10m, 1100m));
        var line = (await Receipts.GetAsync(gr.Id, None)).Lines[0];
        (line.ReturnedQty, line.InvoicedQty).Should().Be((0m, 10m));
        // Void only once; a stale updatedAt is 409
        var again = () => Service.VoidAsync(voided.VendorReturnId, voided.UpdatedAt, "lee", None);
        var stale = () => Service.VoidAsync(voided.VendorReturnId, saved.UpdatedAt, "lee", None);
        (await again.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(VendorReturnRules.VoidCode);
        await stale.Should().ThrowAsync<ConcurrencyException>();
        (await Service.ReturnableLinesAsync(gr.Id, None)).Single().ReturnableQty.Should().Be(10m);
    }

    [DatabaseFact, Trait("Id", "MM-UT-790"), Trait("Id", "MM-UT-104")]
    public async Task AReceiptWithAReturn_CannotBeChangedOrDeleted_UntilTheReturnIsVoided()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        var created = await Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 1m)), "kim", None);
        var receipt = await Receipts.GetAsync(gr.Id, None);

        var delete = () => Receipts.DeleteAsync(gr.Id, receipt.UpdatedAt, "kim", None);
        (await delete.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(GoodsReceiptRules.LockedCode);

        var saved = await Service.GetAsync(created.VendorReturnId, None);
        await Service.VoidAsync(saved.VendorReturnId, saved.UpdatedAt, "kim", None);
        await Receipts.DeleteAsync(gr.Id, (await Receipts.GetAsync(gr.Id, None)).UpdatedAt, "kim", None);
        (await StockAsync(m.Item)).Should().Be((0m, 0m));
    }

    [DatabaseFact, Trait("Id", "MM-UT-781"), Trait("Id", "MM-UT-783"), Trait("Id", "MM-UT-784"), Trait("Id", "MM-UT-004")]
    public async Task TheReceipt_TheQty_AndTheDate_AreChecked()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m), (m.Service, 1m));
        var other = await ReceiveAsync(m, GrDt, (m.Item, 1m));

        var missing = () => Service.CreateAsync(new SaveVendorReturnRequest(-1, ReturnDt, null, [new(gr.Lines[0].Id, null, 1m)]), "kim", None);
        var foreignLine = () => Service.CreateAsync(Request(gr, ReturnDt, (other.Lines[0], 1m)), "kim", None);
        var service = () => Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[1], 1m)), "kim", None);
        var tooMany = () => Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 11m)), "kim", None);
        var early = () => Service.CreateAsync(Request(gr, GrDt.AddDays(-1), (gr.Lines[0], 1m)), "kim", None);

        (await missing.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(VendorReturnRules.ReceiptCode);
        (await foreignLine.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(VendorReturnRules.ReceiptCode);
        (await service.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(VendorReturnRules.QtyCode);
        (await tooMany.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(1, 10m);
        (await early.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(VendorReturnRules.DateCode);
        (await CountAsync("SELECT count(*) FROM mm_vendor_return WHERE goods_receipt_id = @Id", gr.Id)).Should().Be(0);

        // MM-BR-784, MM-BR-004: close_year_month is the first open month, so November is closed
        await CloseMonthAsync("202612");
        try
        {
            var closed = () => Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 1m)), "kim", None);
            (await closed.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(InventoryClosing.ClosedMonth);
        }
        finally
        {
            await CloseMonthAsync(null);
        }
    }

    [DatabaseFact, Trait("Id", "MM-UT-703"), Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-601"), Trait("Rule", "MM-BR-713")]
    public async Task ALine_LeavesTheWarehouseItNames_AndItsVoidPutsTheStockBackThere()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await PostAsync(new StockMovementRequest(MovementType.UnplannedReceipt, GrDt, m.Item, m.Second, 5m, 100m));

        var created = await Service.CreateAsync(
            new SaveVendorReturnRequest(gr.Id, ReturnDt, null, [new(gr.Lines[0].Id, m.Second, 3m)]), "kim", None);
        var saved = await Service.GetAsync(created.VendorReturnId, None);

        saved.Lines.Single().Should().Match<VendorReturnLineDto>(l => l.WarehouseId == m.Second && l.LocationCode == "*");
        (await OnHandAsync(m.Item, m.Main), await OnHandAsync(m.Item, m.Second)).Should().Be((10m, 2m));
        await Service.VoidAsync(saved.VendorReturnId, saved.UpdatedAt, "kim", None);
        (await OnHandAsync(m.Item, m.Main), await OnHandAsync(m.Item, m.Second)).Should().Be((10m, 5m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T05"), Trait("Id", "MM-UT-356"), Trait("Id", "MM-UT-355"), Trait("Id", "MM-UT-353"),
     Trait("Id", "MM-UT-354"), Trait("Rule", "MM-BR-360"), Trait("Rule", "MM-BR-362"), Trait("Rule", "MM-BR-363")]
    public async Task ALotManagedLine_LeavesItsReceiptLot_WhoseBalanceMustCoverIt_EvenInAllowInMonth()
    {
        var m = await MastersAsync();
        await ModeAsync(NegativeStockModeCode.AllowInMonth);
        var first = await ReceiveAsync(m, GrDt, (m.LotItem, 5m));
        var second = await ReceiveAsync(m, GrDt, (m.LotItem, 5m));
        // The first receipt's lot keeps 2 while the item has 7
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, GrDt, m.LotItem, m.Main, -3m, LotId: first.Lines[0].LotId));

        var ok = await Service.CreateAsync(Request(second, ReturnDt, (second.Lines[0], 2m)), "kim", None);
        var short_ = () => Service.CreateAsync(Request(first, ReturnDt, (first.Lines[0], 4m)), "kim", None);

        (await Service.GetAsync(ok.VendorReturnId, None)).Lines.Single().LotNo.Should().Be(second.Lines[0].LotNo).And.NotBe("*");
        (await LotOnHandAsync(m.LotItem, second.Lines[0].LotId!.Value)).Should().Be(3m);
        (await short_.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(LotRules.NegativeCode);

        // A receipt line of a lot-managed item that lost its lot cannot be returned (MM-BR-355)
        await ExecuteAsync(
            "UPDATE mm_goods_receipt_line gl SET lot_id = (SELECT l.id FROM mm_lot l WHERE l.item_id = gl.item_id AND l.lot_no = '*') WHERE gl.id = @Id",
            first.Lines[0].Id);
        var noLot = () => Service.CreateAsync(Request(first, ReturnDt, (first.Lines[0], 1m)), "kim", None);
        (await noLot.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(LotRules.RequiredCode);
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T06"), Trait("Id", "MM-UT-001"), Trait("Rule", "MM-BR-602")]
    public async Task Deny_RefusesAReturnAboveTheWarehouseStock()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, GrDt.AddDays(1), m.Item, m.Main, -8m));

        var act = () => Service.CreateAsync(Request(gr, ReturnDt, (gr.Lines[0], 4m)), "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(StockPolicy.InsufficientStock);
        (await StockAsync(m.Item)).Should().Be((2m, 200m));
        (await CountAsync("SELECT count(*) FROM mm_vendor_return WHERE goods_receipt_id = @Id", gr.Id)).Should().Be(0);
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T07"), Trait("Id", "MM-UT-002"), Trait("Rule", "MM-BR-003")]
    public async Task AllowInMonth_SavesANegativeBalanceInTheMonth_AndMarksTheMovement()
    {
        var m = await MastersAsync();
        await ModeAsync(NegativeStockModeCode.AllowInMonth);
        var (gr, _) = await NegativeInTheMonthAsync(m);

        var created = await Service.CreateAsync(Request(gr, GrDt.AddDays(1), (gr.Lines[0], 4m)), "kim", None);

        (await QueryAsync<bool>("SELECT negative_stock FROM mm_goods_movement WHERE ref_key = @No", new { No = created.ReturnNo }))
            .Should().Equal(true);
        (await StockAsync(m.Item)).Should().Be((3m, 300m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T08"), Trait("Id", "MM-UT-009")]
    public async Task Deny_RefusesAPastReturnThatMakesALaterBalanceNegative()
    {
        var m = await MastersAsync();
        var (gr, issueDt) = await NegativeInTheMonthAsync(m);

        var act = () => Service.CreateAsync(Request(gr, GrDt.AddDays(1), (gr.Lines[0], 4m)), "kim", None);

        var error = (await act.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args[2]).Should().Be((PointInTimeStock.NegativeOnDate, issueDt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [DatabaseFact, Trait("Id", "MM-UC-033-T09"), Trait("Id", "MM-UT-010")]
    public async Task AllowInMonth_RefusesANegativeMonthEnd_AlsoWhenTheLastDayHasNoMovement()
    {
        var m = await MastersAsync();
        await ModeAsync(NegativeStockModeCode.AllowInMonth);
        // October: 10 in, 8 out; November: 5 in. October 31 has no movement
        var october = new DateOnly(2026, 10, 5);
        var gr = await ReceiveAsync(m, october, (m.Item, 10m));
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, october.AddDays(15), m.Item, m.Main, -8m));
        await ReceiveAsync(m, GrDt, (m.Item, 5m));

        var act = () => Service.CreateAsync(Request(gr, october.AddDays(5), (gr.Lines[0], 4m)), "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PointInTimeStock.NegativeAtMonthEnd);
    }

    private static SaveVendorReturnRequest Request(GoodsReceiptDto gr, DateOnly returnDt, params (GoodsReceiptLineDto Line, decimal Qty)[] lines) =>
        new(gr.Id, returnDt, null, [.. lines.Select(l => new SaveVendorReturnLineRequest(l.Line.Id, null, l.Qty))]);

    // 10 in on the receipt date, 8 out the week after, 5 in later in November: a return of 4 the day after the receipt leaves −2
    // between the issue and the second receipt and 3 at the month end
    private async Task<(GoodsReceiptDto Gr, DateOnly IssueDt)> NegativeInTheMonthAsync(Masters m)
    {
        var gr = await ReceiveAsync(m, GrDt, (m.Item, 10m));
        var issueDt = GrDt.AddDays(6);
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, issueDt, m.Item, m.Main, -8m));
        await ReceiveAsync(m, InvoiceDt, (m.Item, 5m));
        return (gr, issueDt);
    }

    private Task<GoodsReceiptDto> ReceiveAsync(Masters m, DateOnly grDt, params (long Item, decimal Qty)[] lines) =>
        Receipts.CreateAsync(
            new SaveGoodsReceiptRequest(
                m.Vendor, grDt, m.Main, "dn", null, null, null,
                [.. lines.Select(l => new SaveGoodsReceiptLineRequest(null, l.Item, null, null, l.Qty, 100m, null))], null),
            "kim", None);

    private Task<SupplierInvoiceDto> InvoiceAsync(Masters m, string refNo, DateOnly invoiceDt, params (GoodsReceiptLineDto Line, decimal Qty, decimal Prc)[] lines) =>
        Invoices.CreateAsync(
            new SaveSupplierInvoiceRequest(
                m.Vendor, refNo + m.Key, invoiceDt, null, null, null, false, null,
                [.. lines.Select(l => new SaveSupplierInvoiceLineRequest(null, l.Line.Id, l.Qty, l.Prc))], null)
            {
                ConfirmPriceDifference = true,
            },
            "kim", None);

    private async Task PostAsync(StockMovementRequest request)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await Inventory.PostAsync([request], "kim", uow.Transaction, None);
        await uow.CommitAsync(None);
    }

    private sealed record Masters(long Vendor, long Item, long Service, long LotItem, long Main, long Second, string Key);

    // A USD vendor whose default tax code is a 10% VAT code, an inventory item, a service item, a lot-managed item, the default
    // warehouse and a second one with its Location '*'. The negative stock mode is DENY unless a test changes it
    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync("UPDATE mm_inventory_setting SET negative_stock_mode = 'DENY', over_receipt_mode = 'DENY'");
        var ids = await connection.QuerySingleAsync<(long Vendor, long Item, long Service, long LotItem, long Main, long Second)>(
            """
            WITH t AS (INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by)
                       VALUES ('V' || @Key, 'VAT_STANDARD', 10, 't', 't') RETURNING id),
                 v AS (INSERT INTO bc_vendor (v_name, currency_code, tax_code_id, created_by, updated_by)
                       SELECT 'Vendor ' || @Key, 'USD', id, 't', 't' FROM t RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('I' || @Key, 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('S' || @Key, 'Freight', 'SERVICE', 't', 't') RETURNING id),
                 l AS (INSERT INTO bc_item (item_cd, item_name, type, lot_managed, lot_managed_from, created_by, updated_by)
                       VALUES ('L' || @Key, 'Paint', 'INVENTORY', true, '2026-10-01', 't', 't') RETURNING id),
                 w AS (INSERT INTO bc_warehouse (warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
                       SELECT 'W' || @Key, 'Second', id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id)
            SELECT (SELECT id FROM v), (SELECT id FROM i), (SELECT id FROM s), (SELECT id FROM l),
                   (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM w)
            """,
            new { Key = key });
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_location (warehouse_id, location_code, is_system, created_by, updated_by)
            VALUES (@Second, '*', true, 't', 't') ON CONFLICT (warehouse_id, location_code) DO NOTHING
            """, new { ids.Second });
        return new Masters(ids.Vendor, ids.Item, ids.Service, ids.LotItem, ids.Main, ids.Second, key);
    }

    private async Task ModeAsync(string negativeStockMode)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync("UPDATE mm_inventory_setting SET negative_stock_mode = @Mode", new { Mode = negativeStockMode });
    }

    // The test schema has no company row until one is set up; a US company keeps the USD base currency of the other tests
    private async Task CloseMonthAsync(string? closeYearMonth)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            SELECT 'MAIN', 'Quro', 'US', 'USD', 'en', 'UTC', 't', 't' WHERE NOT EXISTS (SELECT 1 FROM bc_company);
            UPDATE bc_company SET close_year_month = @Close;
            """, new { Close = closeYearMonth });
    }

    // Movements of a document in id order: type, line, qty, amount, document date and whether it is a reversal
    private async Task<List<(string MovType, int RefSeq, decimal Qty, decimal Amount, DateOnly DocumentDt, bool Reversal)>> MovementsAsync(string refKey)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. (await connection.QueryAsync<(string, int, decimal, decimal, DateTime, bool)>(
                """
                SELECT mov_type, ref_seq, qty, amount, document_dt, parent_movement_id IS NOT NULL
                FROM mm_goods_movement WHERE ref_key = @No ORDER BY id
                """, new { No = refKey }))
            .Select(r => (r.Item1, r.Item2, r.Item3, r.Item4, DateOnly.FromDateTime(r.Item5), r.Item6))];
    }

    // The item's stock qty and value over every warehouse
    private async Task<(decimal Qty, decimal Value)> StockAsync(long item) =>
        (await QueryAsync<(decimal, decimal)>(
            "SELECT coalesce(sum(qty), 0), coalesce(sum(amount), 0) FROM mm_goods_movement WHERE item_id = @Item", new { Item = item })).Single();

    private async Task<decimal> OnHandAsync(long item, long warehouse) =>
        (await QueryAsync<decimal>(
            "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = @Item AND warehouse_id = @Warehouse",
            new { Item = item, Warehouse = warehouse })).Single();

    private async Task<decimal> LotOnHandAsync(long item, long lot) =>
        (await QueryAsync<decimal>(
            "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = @Item AND lot_id = @Lot", new { Item = item, Lot = lot })).Single();

    private async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? args)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, args)];
    }

    private async Task<int> CountAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(sql, new { Id = id });
    }

    private async Task ExecuteAsync(string sql, long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(sql, new { Id = id });
    }

    private sealed class FixedClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => VendorReturnServiceTests.Today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }

    [GeneratedRegex(@"^VR2611\d{6}$")]
    private static partial Regex ReturnNumber();

    [GeneratedRegex(@"^VI2611\d{6}$")]
    private static partial Regex InvoiceNumber();
}
