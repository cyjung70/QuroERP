using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Common.Posting;
using QuroErp.Application.Sd.Customers;
using QuroErp.Application.Sd.Quotations;
using QuroErp.Application.Sd.SalesOrders;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Sd.Shipments;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;
using QuroErp.Infrastructure.Tests.Common.Validation;

namespace QuroErp.Infrastructure.Tests.Sd.Shipments;

/// <summary>Taking confirmed shipments and sales orders back to drafts, the last step first (TASK-CORE-114, BC-BR-607·608·610).</summary>
public partial class ShipmentServiceTests
{
    private SalesOrderService Orders => new(
        db.Get<ISalesOrderRepository>(), db.Get<ICustomerRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IBusinessPlaceRepository>(),
        new ExchangeRateService(
            db.Get<IExchangeRateRepository>(), db.Get<ICurrencyRepository>(), db.Get<ILocalizationRepository>(), new FixedClock(),
            db.Get<IUnitOfWorkFactory>(), db.Company),
        new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company), new CodeValidator(db.Get<ICodeRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company),
        db.Get<IUnitOfWorkFactory>(), db.Company, db.Get<IQuotationRepository>(), new FixedClock(), db.CodeExistence(), db.Get<IDocumentConfirmRepository>());

    [DatabaseFact, Trait("Id", "BC-UT-607"), Trait("Id", "BC-UT-608"), Trait("Id", "BC-UT-610"),
     Trait("Rule", "BC-BR-607"), Trait("Rule", "BC-BR-608"), Trait("Rule", "BC-BR-610")]
    public async Task Unconfirm_TheOrderWaitsForItsShipment_TheShipmentGivesBackStockQtyAndInvoice_ThenTheOrderIsADraft()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipAndBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var so = await OrderAsync(m, ShipAndBill, (m.Item, 10m, 100m, 0m, m.NoTax));
        var sh = await Service.CreateAsync(Request(m, OrderLine(so.Lines[0], m.Item, 4m)), "kim", None);
        var invoiceId = sh.SalesInvoiceId!.Value;

        // BC-BR-607: the order has a shipment, so it is not unconfirmed and its read says so
        var order = await Orders.GetAsync(so.Id, None);
        (order.ConfirmStatus, order.CanUnconfirm).Should().Be(("CF", false));
        var orderFirst = () => Orders.UnconfirmAsync(so.Id, new UnconfirmDocumentRequest(order.UpdatedAt), "lee", None);
        var blocked = (await orderFirst.Should().ThrowAsync<DomainException>()).Which;
        (blocked.Code, blocked.Args[0], blocked.Args[1]).Should().Be((DocumentConfirmStatus.NextStageCode, (object)NextDocumentType.Shipment, (object)sh.ShipNo));
        sh.CanUnconfirm.Should().BeTrue();

        var draft = await Service.UnconfirmAsync(sh.Id, new UnconfirmDocumentRequest(sh.UpdatedAt), "lee", None);

        (draft.ShipNo, draft.ConfirmStatus, draft.CanUnconfirm, draft.Status, draft.SalesInvoiceId).Should().Be((sh.ShipNo, "DR", false, "OP", (long?)null));
        draft.Lines.Select(l => (l.ShipQty, l.SalesOrderLineId)).Should().Equal((4m, (long?)so.Lines[0]));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
        (await OrderLineAsync(so.Lines[0])).Should().Be((0m, 0m));
        (await InvoiceAsync(invoiceId)).Status.Should().Be("VO");
        (await InvoiceLinesAsync(invoiceId)).Select(l => (l.OrderLine, l.ShipmentLine)).Should().Equal(((long?)null, (long?)null));
        // BC-BR-608: every posting has its reversal, the issue on the shipment's own date
        (await MovementsAsync(sh.ShipNo)).Select(x => (x.MovType, x.Qty, x.ReversalDt))
            .Should().Equal(("DN", -4m, (DateOnly?)null), ("DN", 4m, (DateOnly?)ShipDt));
        (await db.OutboxAsync("SH", sh.Id)).Select(e => e.EventType)
            .Should().Equal(PostingEventTypes.GoodsIssuePosted, PostingEventTypes.GoodsIssueReversed);
        (await db.OutboxAsync("DN", invoiceId)).Select(e => e.EventType)
            .Should().Equal(PostingEventTypes.SalesInvoicePosted, PostingEventTypes.SalesInvoiceVoided);

        // A draft is not unconfirmed again
        var again = () => Service.UnconfirmAsync(sh.Id, new UnconfirmDocumentRequest(draft.UpdatedAt), "lee", None);
        (await again.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.DraftCode);
        // BC-TS-010: the same request again, with its old version, is told the status before the version
        var sameRequest = () => Service.UnconfirmAsync(sh.Id, new UnconfirmDocumentRequest(sh.UpdatedAt), "lee", None);
        (await sameRequest.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.DraftCode);

        // BC-BR-607: the draft shipment still follows the order
        order = await Orders.GetAsync(so.Id, None);
        var whileDraft = () => Orders.UnconfirmAsync(so.Id, new UnconfirmDocumentRequest(order.UpdatedAt), "lee", None);
        (await whileDraft.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(DocumentConfirmStatus.NextStageCode);

        // The draft is confirmed again with a new invoice, then taken back and deleted
        var confirmed = await Service.ConfirmAsync(sh.Id, new ConfirmShipmentRequest(draft.UpdatedAt), "lee", None);
        (confirmed.ConfirmStatus, confirmed.CanUnconfirm).Should().Be(("CF", true));
        confirmed.SalesInvoiceId.Should().NotBeNull().And.NotBe(invoiceId);
        (await OnHandAsync(m.Item, m.Main)).Should().Be(16m);
        draft = await Service.UnconfirmAsync(sh.Id, new UnconfirmDocumentRequest(confirmed.UpdatedAt), "lee", None);
        await Service.DeleteAsync(sh.Id, draft.UpdatedAt, None);

        // The last step is gone, so the order is unconfirmed
        order = await Orders.GetAsync(so.Id, None);
        order.CanUnconfirm.Should().BeTrue();
        var orderDraft = await Orders.UnconfirmAsync(so.Id, new UnconfirmDocumentRequest(order.UpdatedAt), "lee", None);
        (orderDraft.SoNo, orderDraft.ConfirmStatus, orderDraft.CanUnconfirm).Should().Be((so.SoNo, "DR", false));
        (await QueryAsync<(string, string?, bool)>(
                "SELECT confirm_status, confirmed_by, confirmed_at IS NULL FROM sd_sales_order WHERE id = @Id", new { so.Id }))
            .Single().Should().Be(("DR", (string?)null, true));
        (await OnHandAsync(m.Item, m.Main)).Should().Be(20m);
    }

    [DatabaseFact, Trait("Id", "BC-UT-608"), Trait("Id", "BC-UT-610"), Trait("Rule", "BC-BR-608"), Trait("Rule", "BC-BR-610")]
    public async Task Unconfirm_InAClosedInventoryMonth_IsMmE002_AndCanUnconfirmIsFalse()
    {
        await ModeAsync("DENY");
        var m = await MastersAsync(ShipThenBill);
        await ReceiveAsync(m.Item, m.Main, 20m);
        var sh = await Service.CreateAsync(Request(m, Direct(m.Item, 2m, 120m, m.NoTax)), "kim", None);
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var close = await connection.ExecuteScalarAsync<string?>(
            "SELECT close_year_month FROM bc_company WHERE id = @Id", new { Id = db.Company.CompanyId });
        // November (the shipment's month) is closed: December is the first open month
        await connection.ExecuteAsync("UPDATE bc_company SET close_year_month = '202612' WHERE id = @Id", new { Id = db.Company.CompanyId });
        try
        {
            (await Service.GetAsync(sh.Id, None)).CanUnconfirm.Should().BeFalse();
            var unconfirm = () => Service.UnconfirmAsync(sh.Id, new UnconfirmDocumentRequest(sh.UpdatedAt), "lee", None);
            (await unconfirm.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(InventoryClosing.ClosedMonth);
        }
        finally
        {
            await connection.ExecuteAsync(
                "UPDATE bc_company SET close_year_month = @Close WHERE id = @Id", new { Close = close, Id = db.Company.CompanyId });
        }
        (await Service.GetAsync(sh.Id, None)).ConfirmStatus.Should().Be("CF");
        (await OnHandAsync(m.Item, m.Main)).Should().Be(18m);
    }
}
