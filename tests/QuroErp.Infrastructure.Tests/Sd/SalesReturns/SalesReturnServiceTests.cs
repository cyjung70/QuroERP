using System.Globalization;
using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Confirm;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Inventory;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Application.Sd.SalesReturns;
using QuroErp.Application.Sd.Shipments;
using QuroErp.Contracts.Sd.SalesReturns;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Sd.SalesReturns;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Validation;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Sd.SalesReturns;

/// <summary>Own schema for sales return tests: the services commit and change the negative stock mode.</summary>
[CollectionDefinition(Name)]
public sealed class SalesReturnSchemaDefinition : ICollectionFixture<AuthSchemaFixture>
{
    public const string Name = "SalesReturnSchema";
}

/// <summary>
/// SalesReturnService with the Dapper repositories, the shipment, Credit Memo and inventory services on real PostgreSQL (SD-UC-052).
/// Without a company the base currency is USD. Stock is received at 50 on <see cref="ShipDt"/>, shipped the same day, returned on
/// <see cref="ReturnDt"/>, and today is <see cref="Today"/>; each test makes its own customer and items.
/// </summary>
[Collection(SalesReturnSchemaDefinition.Name)]
public partial class SalesReturnServiceTests(AuthSchemaFixture db)
{
    private const string ShipAndBill = "SHIP_AND_BILL";
    private const string ShipThenBill = "SHIP_THEN_BILL";
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly ShipDt = new(2026, 11, 4);
    private static readonly DateOnly ReturnDt = new(2026, 11, 5);
    private static readonly DateOnly Today = new(2026, 11, 10);

    private SalesReturnService Service => new(
        db.Get<ISalesReturnRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), Inventory, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new FixedClock(),
        db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(), db.SalesDocuments(), db.Get<IDocumentConfirmRepository>());

    private ShipmentService Shipments => new(
        db.Get<IShipmentRepository>(), db.Get<ICustomerRepository>(), db.Get<ISalesOrderRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IBusinessPlaceRepository>(), db.Get<IWarehouseRepository>(), Rates,
        Inventory, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), new FixedClock(), db.Get<IUnitOfWorkFactory>(), db.Company,
        db.Publisher(), db.SalesDocuments(), db.CodeExistence(), db.Get<IDocumentConfirmRepository>());

    private CreditMemoService Memos => new(
        db.Get<ICreditMemoRepository>(), db.Get<ICustomerRepository>(), db.Get<ISalesOrderRepository>(), db.Get<IShipmentRepository>(),
        db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company), db.Get<ILocalizationRepository>(),
        db.Get<IBusinessPlaceRepository>(), Rates, new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company), db.Get<IUnitOfWorkFactory>(), db.Company, db.Publisher(),
        db.SalesDocuments());

    private ExchangeRateService Rates => new(
        db.Get<IExchangeRateRepository>(), db.Get<ICurrencyRepository>(), db.Get<ILocalizationRepository>(), new FixedClock(),
        db.Get<IUnitOfWorkFactory>(), db.Company);

    private InventoryService Inventory => new(
        db.Get<IInventoryRepository>(), db.Get<IInventorySettingRepository>(), db.Get<ISetComponentRepository>(),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), db.Get<ICompanyReferenceRepository>(), db.Company);

    [DatabaseFact, Trait("Id", "SD-UC-052-T01"), Trait("Id", "SD-UT-552"), Trait("Id", "SD-UT-555"), Trait("Id", "SD-UT-557"),
     Trait("Id", "SD-UT-560"), Trait("Rule", "SD-BR-231"), Trait("Rule", "SD-BR-208"), Trait("Rule", "MM-BR-005")]
    public async Task ShipAndBill_TheStockComesBackAtTheIssueCost_AndTheBilledQtyIsCredited()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m, price: 50m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.Vat10)), "kim", None);
        // The moving average moves away from the issue cost before the return
        await ReceiveAsync(m.Item, 16m, price: 80m, date: ReturnDt);

        var created = await Service.CreateAsync(
            new SaveSalesReturnRequest(sh.Id, ReturnDt, [false, true], "damaged", [new(sh.Lines[0].Id, null, 3m)]), "kim", None);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        ReturnNumber().IsMatch(created.ReturnNo).Should().BeTrue(created.ReturnNo);
        MemoNumber().IsMatch(created.CreditMemoNo!).Should().BeTrue(created.CreditMemoNo);
        (saved.Status, saved.ShipNo, saved.CustomerId, saved.ReturnDt, saved.Remarks).Should().Be(("OP", sh.ShipNo, m.Customer, ReturnDt, "damaged"));
        saved.Reasons.Should().Equal(false, true, false, false, false, false, false, false);
        saved.Lines.Select(l => (l.Seq, l.ShipmentLineId, l.WarehouseId, l.LotNo, l.ReturnQty, l.UnbilledQty, l.CreditQty, l.CostPrc))
            .Should().Equal((1, sh.Lines[0].Id, m.Main, "*", 3m, 0m, 3m, 50m));
        // SD-UC-052-T01: in at the issue cost 50, not the moving average
        (await MovementsAsync(created.ReturnNo)).Should().Equal(("RT", 1, 3m, 150m, (DateOnly?)null));
        (await StockAsync(m.Item)).Should().Be((35m, 1000m - 200m + 1280m + 150m));
        (await ShipmentLineAsync(sh.Lines[0].Id)).Should().Be((3m, 0m));

        // SD-BR-557: customer, date and reasons of the return; price, tax code, currency and rate of the invoice
        saved.CreditMemo.Should().Be(new SalesReturnCreditMemoDto(created.CreditMemoId!.Value, created.CreditMemoNo!, "OP", 330m, 330m));
        var memo = await Memos.GetAsync(created.CreditMemoId.Value, None);
        (memo.CustomerId, memo.DnDt, memo.CurrencyCode, memo.ExchangeRate, memo.MadeByDocument, memo.Restocked)
            .Should().Be((m.Customer, ReturnDt, "USD", 1m, true, false));
        memo.Reasons.Should().Equal(false, true, false, false, false, false, false, false);
        memo.Lines.Select(l => (l.ItemId, l.DnQty, l.DnPrc, l.TaxCodeId, l.SupplyAmt, l.TaxAmt)).Should().Equal((m.Item, 3m, 100m, m.Vat10, 300m, 30m));
        (await QueryAsync<long?>(
                "SELECT l.sales_return_line_id FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = @Id", new { Id = memo.Id }))
            .Should().Equal(saved.Lines[0].Id);
        (await Service.SearchAsync(new(m.Customer, ReturnDt, ReturnDt, "op"), None))
            .Should().ContainSingle(s => s.SalesReturnId == created.SalesReturnId && s.ShipNo == sh.ShipNo && s.CreditMemoNo == memo.DnNo);
        (await db.OutboxAsync("SR", created.SalesReturnId)).Select(e => e.EventType).Should().Equal("GoodsReceiptPosted");
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T02"), Trait("Id", "SD-UT-556"), Trait("Id", "SD-UT-115"), Trait("Id", "SD-UT-166")]
    public async Task ShipThenBill_TheUnbilledQtyIsTakenFirst_WithoutACreditMemo_AndLeavesTheInvoiceImport()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipThenBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 5m, 100m, m.NoTax)), "kim", None);

        var first = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 2m)), "kim", None);

        (first.CreditMemoId, first.CreditMemoNo).Should().Be(((long?)null, (string?)null));
        (await Service.GetAsync(first.SalesReturnId, None)).Lines.Single().Should().Match<SalesReturnLineDto>(l => l.UnbilledQty == 2m && l.CreditQty == 0m);
        (await Service.ReturnableLinesAsync(sh.Id, None)).Select(l => (l.ShipmentLineId, l.ShipQty, l.ReturnedQty, l.ReturnableQty, l.UnbilledQty))
            .Should().Equal((sh.Lines[0].Id, 5m, 2m, 3m, 3m));
        // SD-BR-115: the invoice import offers what is left to bill
        (await Shipments.UnbilledLinesAsync(m.Customer, "USD", None)).Select(l => (l.ShipNo, l.UnbilledQty)).Should().Equal((sh.ShipNo, 3m));

        // The 3 left are billed at 120; a second return of 2 has nothing left to bill and credits the invoice
        var invoice = await BillAsync(m, sh.Lines[0].Id, 3m, 120m);
        var second = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 2m)), "kim", None);

        (await Service.GetAsync(second.SalesReturnId, None)).Lines.Single().Should().Match<SalesReturnLineDto>(l => l.UnbilledQty == 0m && l.CreditQty == 2m);
        (await Memos.GetAsync(second.CreditMemoId!.Value, None)).Lines.Select(l => (l.DnQty, l.DnPrc)).Should().Equal((2m, 120m));
        (await ShipmentLineAsync(sh.Lines[0].Id)).Should().Be((4m, 2m));
        (await Shipments.UnbilledLinesAsync(m.Customer, "USD", None)).Should().BeEmpty();
        // SD-BR-166: billed 3 of the 5 − 2 returned unbilled is billed in full
        (await Shipments.GetAsync(sh.Id, None)).Status.Should().Be("BL");
        invoice.Should().BePositive();
    }

    [DatabaseFact, Trait("Id", "BC-UT-553"), Trait("Rule", "BC-BR-553"), Trait("Rule", "BC-BR-544")]
    public async Task TheCreditMemoOfAVatIncludedInvoice_IsVatIncluded_AndTakesTheVatOutOfItsAmounts()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 110m, m.Vat10)), "kim", None);
        await ExecuteAsync("UPDATE sd_sales_invoice SET tax_included = true WHERE customer_id = @Id", m.Customer);

        var created = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 3m)), "kim", None);
        var memo = await Memos.GetAsync(created.CreditMemoId!.Value, None);

        memo.TaxIncluded.Should().BeTrue();
        memo.Lines.Select(l => (l.DnPrc, l.SupplyAmt, l.TaxAmt)).Should().Equal((110m, 300m, 30m));
        (await Service.GetAsync(created.SalesReturnId, None)).CreditMemo!.TotAmt.Should().Be(330m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-556"), Trait("Rule", "BC-BR-556")]
    public async Task AReturnOfInvoicesWithAndWithoutVat_Is400BcE556_AndSavesNothing()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipThenBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);
        await BillAsync(m, sh.Lines[0].Id, 2m, 100m);
        var included = await BillAsync(m, sh.Lines[0].Id, 2m, 100m);
        await ExecuteAsync("UPDATE sd_sales_invoice SET tax_included = true WHERE id = @Id", included);
        var stock = await StockAsync(m.Item);

        var create = () => Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 4m)), "kim", None);

        (await create.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("BC-E-556");
        (await CountAsync("SELECT count(*) FROM sd_sales_return WHERE shipment_id = @Id", sh.Id)).Should().Be(0);
        (await CountAsync("SELECT count(*) FROM sd_sales_invoice WHERE customer_id = @Id AND type = 'CM'", m.Customer)).Should().Be(0);
        (await StockAsync(m.Item)).Should().Be(stock);
        (await ShipmentLineAsync(sh.Lines[0].Id)).Should().Be((0m, 0m));
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T03"), Trait("Id", "SD-UT-559")]
    public async Task AReturnWhoseCreditMemoIsApplied_CannotBeVoided()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);
        var created = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 2m)), "kim", None);
        // An application against an invoice takes part of the negative balance (SD-BR-251)
        await ExecuteAsync("UPDATE sd_sales_invoice SET bal_amt = tot_dn_amt + 50 WHERE id = @Id", created.CreditMemoId!.Value);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        var voiding = () => Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);

        (await voiding.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(SalesReturnRules.VoidCode);
        (await Service.GetAsync(created.SalesReturnId, None)).Status.Should().Be(SalesReturnStatus.Open);
    }

    [DatabaseFact, Trait("Id", "SD-UT-559"), Trait("Id", "MM-UT-601"), Trait("Rule", "MM-BR-602")]
    public async Task Void_ReversesTheReceipt_VoidsTheCreditMemo_AndGivesTheQtyBack()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);
        var created = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 3m)), "kim", None);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        var voided = await Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "lee", None);

        (voided.Status, voided.VoidDt, voided.CreditMemo!.Status, voided.CreditMemo.TotAmt, voided.CreditMemo.BalAmt)
            .Should().Be((SalesReturnStatus.Void, (DateOnly?)Today, "VO", 0m, 0m));
        (await MovementsAsync(created.ReturnNo)).Should().Equal(("RT", 1, 3m, 150m, (DateOnly?)null), ("RT", 1, -3m, -150m, Today));
        (await StockAsync(m.Item)).Should().Be((16m, 800m));
        (await ShipmentLineAsync(sh.Lines[0].Id)).Should().Be((0m, 0m));
        (await Service.ReturnableLinesAsync(sh.Id, None)).Single().ReturnableQty.Should().Be(4m);
        (await db.OutboxAsync("SR", created.SalesReturnId)).Select(e => e.EventType).Should().Equal("GoodsReceiptPosted", "GoodsReceiptReversed");
        // Void only once; a stale updatedAt is 409
        var again = () => Service.VoidAsync(voided.SalesReturnId, voided.UpdatedAt, "lee", None);
        var stale = () => Service.VoidAsync(voided.SalesReturnId, saved.UpdatedAt, "lee", None);
        (await again.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.VoidCode);
        await stale.Should().ThrowAsync<ConcurrencyException>();
    }

    [DatabaseFact, Trait("Id", "SD-UT-561"), Trait("Id", "SD-UT-169"), Trait("Rule", "SD-BR-561")]
    public async Task AShipmentWithAReturn_CannotBeVoidedOrChanged_UntilTheReturnIsVoided()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);
        var created = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 1m)), "kim", None);
        var shipped = await Shipments.GetAsync(sh.Id, None);

        var voidShipment = () => Shipments.VoidAsync(sh.Id, shipped.UpdatedAt, "kim", None);
        var changeShipment = () => Shipments.UpdateAsync(sh.Id, Saved(shipped), "kim", None);

        (await voidShipment.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == SalesReturnRules.ShipmentReturnedCode && (string)e.Args[0] == sh.ShipNo);
        (await changeShipment.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.ShipmentReturnedCode);

        var saved = await Service.GetAsync(created.SalesReturnId, None);
        await Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);
        var voided = await Shipments.VoidAsync(sh.Id, (await Shipments.GetAsync(sh.Id, None)).UpdatedAt, "kim", None);

        voided.Status.Should().Be("VO");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
        // A void shipment cannot be returned (SD-BR-551)
        var late = () => Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 1m)), "kim", None);
        (await late.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.ShipmentCode);
    }

    [DatabaseFact, Trait("Id", "SD-UT-558"), Trait("Rule", "SD-BR-558")]
    public async Task TheCreditMemoScreen_CannotChangeOrDeleteTheCreditMemoOfAReturn()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);
        var created = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 1m)), "kim", None);
        var memo = await Memos.GetAsync(created.CreditMemoId!.Value, None);

        var delete = () => Memos.DeleteAsync(memo.Id, memo.UpdatedAt, "kim", None);

        (await delete.Should().ThrowAsync<DomainException>()).Which.Should().Match<DomainException>(
            e => e.Code == SalesReturnRules.MemoLockedCode && (string)e.Args[0] == memo.DnNo);
    }

    [DatabaseFact, Trait("Id", "SD-UT-551"), Trait("Id", "SD-UT-553"), Trait("Id", "SD-UT-554"), Trait("Id", "MM-UT-004")]
    public async Task TheShipment_TheQty_AndTheDate_AreChecked()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax), Direct(m.Service, 1m, 10m, m.NoTax)), "kim", None);
        var other = await Shipments.CreateAsync(Request(m, Direct(m.Item, 1m, 100m, m.NoTax)), "kim", None);

        var missing = () => Service.CreateAsync(new SaveSalesReturnRequest(-1, ReturnDt, null, null, [new(sh.Lines[0].Id, null, 1m)]), "kim", None);
        var foreignLine = () => Service.CreateAsync(Request(sh, ReturnDt, (other.Lines[0].Id, 1m)), "kim", None);
        var service = () => Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[1].Id, 1m)), "kim", None);
        var tooMany = () => Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 5m)), "kim", None);
        var early = () => Service.CreateAsync(Request(sh, ShipDt.AddDays(-1), (sh.Lines[0].Id, 1m)), "kim", None);

        (await missing.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.ShipmentCode);
        (await foreignLine.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.ShipmentCode);
        (await service.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.QtyCode);
        (await tooMany.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(1, 4m);
        (await early.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(SalesReturnRules.DateCode);
        (await CountAsync("SELECT count(*) FROM sd_sales_return WHERE shipment_id = @Id", sh.Id)).Should().Be(0);
        (await Service.ReturnableLinesAsync(sh.Id, None)).Select(l => l.ShipmentLineId).Should().Equal(sh.Lines[0].Id);

        // SD-BR-554, MM-BR-004: close_year_month is the first open month, so November is closed
        await CloseMonthAsync("202612");
        try
        {
            var closed = () => Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 1m)), "kim", None);
            (await closed.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(InventoryClosing.ClosedMonth);
        }
        finally
        {
            await CloseMonthAsync(null);
        }
    }

    [DatabaseFact, Trait("Id", "MM-UT-703"), Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-601"), Trait("Rule", "MM-BR-713")]
    public async Task ALine_ComesBackToTheWarehouseItNames_AndItsVoidTakesTheStockOutOfThere()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);

        var created = await Service.CreateAsync(
            new SaveSalesReturnRequest(sh.Id, ReturnDt, null, null, [new(sh.Lines[0].Id, m.Second, 3m)]), "kim", None);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        saved.Lines.Single().Should().Match<SalesReturnLineDto>(l => l.WarehouseId == m.Second && l.LocationCode == "*");
        (await OnHandAsync(m.Item, m.Main), await OnHandAsync(m.Item, m.Second)).Should().Be((16m, 3m));
        await Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);
        (await OnHandAsync(m.Item, m.Main), await OnHandAsync(m.Item, m.Second)).Should().Be((16m, 0m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-555"), Trait("Rule", "MM-BR-007"), Trait("Rule", "SD-BR-112")]
    public async Task AKitLine_BringsBackItsComponents_AtTheirIssueCost()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 20m, price: 50m);
        var kit = await KitAsync(m.Key, m.Item, 2m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(kit, 2m, 300m, m.NoTax)), "kim", None);
        await ReceiveAsync(m.Item, 4m, price: 110m, date: ReturnDt);

        var created = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 1m)), "kim", None);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        saved.Lines.Single().Should().Match<SalesReturnLineDto>(l => l.ItemId == kit && l.CostPrc == 100m && l.CreditQty == 1m);
        (await MovementsAsync(created.ReturnNo)).Should().Equal(("RT", 1, 2m, 100m, (DateOnly?)null));
        (await QueryAsync<(long, long?)>("SELECT item_id, set_item_id FROM mm_goods_movement WHERE ref_key = @No", new { No = created.ReturnNo }))
            .Should().Equal((m.Item, (long?)kit));
        (await Memos.GetAsync(created.CreditMemoId!.Value, None)).Lines.Select(l => (l.ItemId, l.DnQty, l.DnPrc)).Should().Equal((kit, 1m, 300m));
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T05"), Trait("Id", "MM-UT-359"), Trait("Id", "MM-UT-355"), Trait("Id", "MM-UT-356"),
     Trait("Id", "MM-UT-353"), Trait("Id", "MM-UT-354"), Trait("Rule", "MM-BR-360"), Trait("Rule", "MM-BR-362"), Trait("Rule", "MM-BR-363")]
    public async Task ALotManagedLine_ComesBackToItsLotOrTheOneNamed_AndItsVoidNeedsTheLotBalance_EvenInAllowInMonth()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.LotItem, 5m, "A1");
        await ReceiveAsync(m.LotItem, 5m, "B1");
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.LotItem, 4m, 100m, m.NoTax) with { LotNo = "b1" }), "kim", None);

        var own = await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 2m)), "kim", None);
        var named = await Service.CreateAsync(
            new SaveSalesReturnRequest(sh.Id, ReturnDt, null, null, [new(sh.Lines[0].Id, null, 1m, "a1")]), "kim", None);
        var unknown = () => Service.CreateAsync(
            new SaveSalesReturnRequest(sh.Id, ReturnDt, null, null, [new(sh.Lines[0].Id, null, 1m, "ZZ9")]), "kim", None);

        (await Service.GetAsync(own.SalesReturnId, None)).Lines.Single().LotNo.Should().Be("B1");
        (await Service.GetAsync(named.SalesReturnId, None)).Lines.Single().LotNo.Should().Be("A1");
        (await LotOnHandAsync(m.LotItem, "A1"), await LotOnHandAsync(m.LotItem, "B1")).Should().Be((6m, 3m));
        (await unknown.Should().ThrowAsync<DomainException>()).Which.Code.Should().BeOneOf(LotRules.RequiredCode, LotRules.InvalidNumberCode);

        // B1 is shipped out again: the void of its return would leave the lot below zero (MM-BR-356)
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, ReturnDt, m.LotItem, m.Main, -3m, LotNo: "B1"));
        var saved = await Service.GetAsync(own.SalesReturnId, None);
        var voiding = () => Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);
        (await voiding.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(LotRules.NegativeCode);
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T06"), Trait("Id", "MM-UT-001"), Trait("Rule", "MM-BR-602")]
    public async Task Deny_RefusesAVoidAboveTheWarehouseStock()
    {
        await ModeAsync("DENY");
        var (m, created) = await ReturnedAsync();
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, ReturnDt.AddDays(1), m.Item, m.Main, -8m));
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        var act = () => Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(StockPolicy.InsufficientStock);
        (await Service.GetAsync(created.SalesReturnId, None)).Status.Should().Be(SalesReturnStatus.Open);
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T07"), Trait("Id", "MM-UT-002"), Trait("Rule", "MM-BR-003")]
    public async Task AllowInMonth_SavesANegativeBalanceInTheMonth_AndMarksTheMovement()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var (m, created) = await ReturnedAsync();
        await NegativeLaterInTheMonthAsync(m);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        await Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);

        (await QueryAsync<bool>(
                "SELECT negative_stock FROM mm_goods_movement WHERE ref_key = @No AND parent_movement_id IS NOT NULL", new { No = created.ReturnNo }))
            .Should().Equal(true);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(3m);
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T08"), Trait("Id", "MM-UT-009")]
    public async Task Deny_RefusesAVoidThatMakesALaterBalanceNegative()
    {
        await ModeAsync("DENY");
        var (m, created) = await ReturnedAsync();
        var issueDt = await NegativeLaterInTheMonthAsync(m);
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        var act = () => Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);

        var error = (await act.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args[2]).Should().Be((PointInTimeStock.NegativeOnDate, issueDt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    [DatabaseFact, Trait("Id", "SD-UC-052-T09"), Trait("Id", "MM-UT-010")]
    public async Task AllowInMonth_RefusesANegativeMonthEnd_AlsoWhenTheLastDayHasNoMovement()
    {
        await ModeAsync("ALLOW_IN_MONTH");
        var (m, created) = await ReturnedAsync();
        // 10 − 4 shipped + 4 returned − 8 issued later in November: the void leaves −2 on November 30, which has no movement
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, Today.AddDays(5), m.Item, m.Main, -8m));
        var saved = await Service.GetAsync(created.SalesReturnId, None);

        var act = () => Service.VoidAsync(saved.SalesReturnId, saved.UpdatedAt, "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PointInTimeStock.NegativeAtMonthEnd);
    }

    // 10 received, 4 shipped and all 4 returned: 10 on hand again
    private async Task<(Masters M, SalesReturnCreatedDto Created)> ReturnedAsync()
    {
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, 10m);
        var sh = await Shipments.CreateAsync(Request(m, Direct(m.Item, 4m, 100m, m.NoTax)), "kim", None);
        return (m, await Service.CreateAsync(Request(sh, ReturnDt, (sh.Lines[0].Id, 4m)), "kim", None));
    }

    // 8 out after today and 5 in later in November: after a void today the balance is 6, then −2 after the issue and 3 at the month end
    private async Task<DateOnly> NegativeLaterInTheMonthAsync(Masters m)
    {
        var issueDt = Today.AddDays(5);
        await PostAsync(new StockMovementRequest(MovementType.GoodsIssue, issueDt, m.Item, m.Main, -8m));
        await ReceiveAsync(m.Item, 5m, date: Today.AddDays(10));
        return issueDt;
    }

    private static SaveShipmentRequest Request(Masters m, params SaveShipmentLineRequest[] lines) =>
        new(m.Customer, ShipDt, null, null, null, null, "Ship " + m.Key, "1 Main St", null, "Dallas", "TX", "75001", "USA", null, null, lines, null);

    private static SaveSalesReturnRequest Request(ShipmentDto sh, DateOnly returnDt, params (long Line, decimal Qty)[] lines) =>
        new(sh.Id, returnDt, null, null, [.. lines.Select(l => new SaveSalesReturnLineRequest(l.Line, null, l.Qty))]);

    // A PUT sends the header and the kept lines as the screen shows them
    private static SaveShipmentRequest Saved(ShipmentDto sh) =>
        new(sh.CustomerId, sh.ShipDt, sh.WarehouseId, sh.CurrencyCode, sh.ExchangeRate, sh.ShipVia, sh.ShipName, sh.ShipAddr1, sh.ShipAddr2,
            sh.ShipCity, sh.ShipState, sh.ShipZipCode, sh.ShipCountry, sh.ShipPhone, sh.Remarks,
            [.. sh.Lines.Select(l => new SaveShipmentLineRequest(
                l.Id, l.ItemId, l.ItemName, l.WarehouseId, l.ShipQty, l.ShipPrc, l.TaxCodeId, l.LotId, null, l.SalesOrderLineId, l.SalesInvoiceLineId))],
            sh.UpdatedAt);

    private static SaveShipmentLineRequest Direct(long item, decimal qty, decimal price, long taxCode) =>
        new(null, item, null, null, qty, price, taxCode, null, null, null, null);

    private sealed record Masters(string Key, long Customer, long Item, long Service, long LotItem, long Main, long Second, long Vat10, long NoTax);

    // A USD customer with this billing flow and a 10% VAT default tax code; an inventory, a service and a lot-managed item; the
    // default warehouse and a second one with its Location '*'. The negative stock mode is set by each test
    private async Task<Masters> MastersAsync(string billingFlow)
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Vat10, long NoTax, long Customer, long Item, long Service, long LotItem, long Main, long Second)>(
            """
            WITH t AS (INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by)
                       VALUES ('V' || @Key, 'VAT_STANDARD', 10, 't', 't') RETURNING id),
                 c AS (INSERT INTO bc_customer (c_name, terms, billing_flow, currency_code, tax_code_id, rep, created_by, updated_by)
                       SELECT 'Customer ' || @Key, 'NET_30', @Flow, 'USD', id, 'DEMO_A', 't', 't' FROM t RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('I' || @Key, 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('S' || @Key, 'Freight', 'SERVICE', 't', 't') RETURNING id),
                 l AS (INSERT INTO bc_item (item_cd, item_name, type, lot_managed, lot_managed_from, created_by, updated_by)
                       VALUES ('L' || @Key, 'Paint', 'INVENTORY', true, '2026-10-01', 't', 't') RETURNING id),
                 w AS (INSERT INTO bc_warehouse (warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
                       SELECT 'W' || @Key, 'Second', id, 't', 't' FROM bc_business_place WHERE is_default RETURNING id)
            SELECT (SELECT id FROM t), (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), (SELECT id FROM c), (SELECT id FROM i),
                   (SELECT id FROM s), (SELECT id FROM l), (SELECT id FROM bc_warehouse WHERE is_default), (SELECT id FROM w)
            """,
            new { Key = key, Flow = billingFlow });
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_location (warehouse_id, location_code, is_system, created_by, updated_by)
            VALUES (@Second, '*', true, 't', 't') ON CONFLICT (warehouse_id, location_code) DO NOTHING
            """, new { ids.Second });
        return new Masters(key, ids.Customer, ids.Item, ids.Service, ids.LotItem, ids.Main, ids.Second, ids.Vat10, ids.NoTax);
    }

    // A Kit of this component and qty (MM-BR-007)
    private async Task<long> KitAsync(string key, long component, decimal qty)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var id = await connection.ExecuteScalarAsync<long>(
            "INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by) VALUES (@Code, 'Kit', 'KIT', 't', 't') RETURNING id",
            new { Code = "K" + key });
        await connection.ExecuteAsync(
            "INSERT INTO sd_bom (parent_item_id, seq, child_item_id, child_qty, created_by, updated_by) VALUES (@Id, 1, @Item, @Qty, 't', 't')",
            new { Id = id, Item = component, Qty = qty });
        return id;
    }

    // An invoice (type IV) of one line that bills the shipment line, as the sales invoice save leaves it (SD-BR-108)
    private async Task<long> BillAsync(Masters m, long shipmentLineId, decimal qty, decimal price)
    {
        var dnNo = "DN" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(StarKeys.Ensure("@Main", "@Item"), new { m.Main, m.Item });
        var id = await connection.ExecuteScalarAsync<long>(
            $"""
            WITH d AS (INSERT INTO sd_sales_invoice (dn_no, customer_id, dn_dt, tot_dn_amt, bal_amt, type, status, currency_code, exchange_rate,
                                                     warehouse_id, business_place_id, billing_flow, rep, created_by, updated_by)
                       SELECT @DnNo, @Customer, @DnDt, @Qty * @Price, @Qty * @Price, 'IV', 'OP', 'USD', 1, @Main, id, 'SHIP_THEN_BILL', 'DEMO_A', 't', 't'
                       FROM bc_business_place WHERE is_default RETURNING id),
                 l AS (INSERT INTO sd_sales_invoice_line (sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, shipment_line_id, warehouse_id,
                                                          location_id, lot_id, tax_code_id, supply_amt, created_by, updated_by)
                       SELECT id, 1, @Item, @Qty, @Price, @Qty * @Price, @Line, @Main, {StarKeys.Location("@Main")}, {StarKeys.Lot("@Item")},
                              @NoTax, @Qty * @Price, 't', 't' FROM d)
            SELECT id FROM d
            """,
            new { DnNo = dnNo, m.Customer, DnDt = ReturnDt, Qty = qty, Price = price, m.Main, m.Item, Line = shipmentLineId, m.NoTax });
        await connection.ExecuteAsync("UPDATE sd_shipment_line SET billed_qty = billed_qty + @Qty WHERE id = @Line", new { Qty = qty, Line = shipmentLineId });
        return id;
    }

    // Receives stock at the price into the default warehouse, on the ship date or the date given
    private async Task ReceiveAsync(long item, decimal qty, string? lotNo = null, DateOnly? date = null, decimal price = 50m)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var main = await connection.ExecuteScalarAsync<long>("SELECT id FROM bc_warehouse WHERE is_default");
        await PostAsync(new StockMovementRequest("GR", date ?? ShipDt, item, main, qty, price, "GR-TEST", 1, LotNo: lotNo));
    }

    private async Task PostAsync(StockMovementRequest request)
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await Inventory.PostAsync([request], "kim", uow.Transaction, None);
        await uow.CommitAsync(None);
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

    // Movements of a document in id order: type, line, qty, amount and, for a reversal, its date
    private async Task<List<(string MovType, int RefSeq, decimal Qty, decimal Amount, DateOnly? ReversalDt)>> MovementsAsync(string refKey) =>
        [.. (await QueryAsync<(string, int, decimal, decimal, DateTime?)>(
                """
                SELECT mov_type, ref_seq, qty, amount, CASE WHEN parent_movement_id IS NULL THEN NULL ELSE document_dt END
                FROM mm_goods_movement WHERE ref_key = @No ORDER BY id
                """, new { No = refKey }))
            .Select(r => (r.Item1, r.Item2, r.Item3, r.Item4, r.Item5 is { } d ? DateOnly.FromDateTime(d) : (DateOnly?)null))];

    // The item's stock qty and value over every warehouse
    private async Task<(decimal Qty, decimal Value)> StockAsync(long item) =>
        (await QueryAsync<(decimal, decimal)>(
            "SELECT coalesce(sum(qty), 0), coalesce(sum(amount), 0) FROM mm_goods_movement WHERE item_id = @Item", new { Item = item })).Single();

    private async Task<decimal> OnHandAsync(long item, long warehouse) =>
        (await QueryAsync<decimal>(
            "SELECT coalesce(sum(onhand_qty), 0) FROM mm_onhand WHERE item_id = @Item AND warehouse_id = @Warehouse",
            new { Item = item, Warehouse = warehouse })).Single();

    private async Task<decimal> LotOnHandAsync(long item, string lotNo) =>
        (await QueryAsync<decimal>(
            """
            SELECT coalesce(sum(h.onhand_qty), 0) FROM mm_onhand h JOIN mm_lot l ON l.id = h.lot_id
            WHERE h.item_id = @Item AND l.lot_no = @LotNo
            """, new { Item = item, LotNo = lotNo })).Single();

    // The shipment line's returned qty and the part of it taken off the qty left to bill
    private async Task<(decimal Returned, decimal ReturnedUnbilled)> ShipmentLineAsync(long id) =>
        (await QueryAsync<(decimal, decimal)>(
            "SELECT returned_qty, returned_unbilled_qty FROM sd_shipment_line WHERE id = @Id", new { Id = id })).Single();

    private async Task<List<T>> QueryAsync<T>(string sql, object parameters)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<T>(sql, parameters)];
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

        public DateOnly Today() => SalesReturnServiceTests.Today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }

    [GeneratedRegex(@"^SR2611\d{6}$")]
    private static partial Regex ReturnNumber();

    [GeneratedRegex(@"^CM2611\d{6}$")]
    private static partial Regex MemoNumber();
}
