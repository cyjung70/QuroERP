using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Common;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.SupplierInvoices;

/// <summary>Taking confirmed supplier invoices back to drafts, the last step first (TASK-CORE-114, BC-BR-607·608·610).</summary>
public partial class SupplierInvoiceServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-607"), Trait("Id", "BC-UT-608"), Trait("Id", "BC-UT-610"),
     Trait("Rule", "BC-BR-607"), Trait("Rule", "BC-BR-608"), Trait("Rule", "BC-BR-610")]
    public async Task Unconfirm_TheReceiptWaitsForItsInvoice_TheInvoiceGivesBackItsQty_ThenTheReceiptIsADraft()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 4m));
        var invoice = await Service.CreateAsync(Request(m, "uc-1", Match(gr.Lines[0])), "kim", None);

        // BC-BR-607: the receipt has an invoice, so it is not unconfirmed
        var receipt = await Receipts.GetAsync(gr.Id, None);
        receipt.CanUnconfirm.Should().BeFalse();
        var receiptFirst = () => Receipts.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(receipt.UpdatedAt), "lee", None);
        var blocked = (await receiptFirst.Should().ThrowAsync<DomainException>()).Which;
        (blocked.Code, blocked.Args[0], blocked.Args[1])
            .Should().Be((DocumentConfirmStatus.NextStageCode, (object)NextDocumentType.SupplierInvoice, (object)invoice.InvoiceNo));
        invoice.CanUnconfirm.Should().BeTrue();

        var draft = await Service.UnconfirmAsync(invoice.Id, new UnconfirmDocumentRequest(invoice.UpdatedAt), "lee", None);

        (draft.InvoiceNo, draft.ConfirmStatus, draft.CanUnconfirm).Should().Be((invoice.InvoiceNo, "DR", false));
        draft.Lines.Select(l => (l.GoodsReceiptLineId, l.Qty)).Should().Equal(((long?)gr.Lines[0].Id, 4m));
        (await Receipts.GetAsync(gr.Id, None)).Lines.Select(l => l.InvoicedQty).Should().Equal(0m);
        (await db.OutboxAsync("VI", invoice.Id)).Select(e => e.EventType)
            .Should().Equal(PostingEventTypes.SupplierInvoicePosted, PostingEventTypes.SupplierInvoiceReversed);
        var again = () => Service.UnconfirmAsync(invoice.Id, new UnconfirmDocumentRequest(draft.UpdatedAt), "lee", None);
        (await again.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.DraftCode);
        // BC-TS-010: the same request again, with its old version, is told the status before the version
        var sameRequest = () => Service.UnconfirmAsync(invoice.Id, new UnconfirmDocumentRequest(invoice.UpdatedAt), "lee", None);
        (await sameRequest.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.DraftCode);

        // BC-BR-607: the draft invoice still follows the receipt; once it is deleted the receipt is unconfirmed
        receipt = await Receipts.GetAsync(gr.Id, None);
        receipt.CanUnconfirm.Should().BeFalse();
        await Service.DeleteAsync(invoice.Id, draft.UpdatedAt, "lee", None);
        receipt = await Receipts.GetAsync(gr.Id, None);
        receipt.CanUnconfirm.Should().BeTrue();
        var receiptDraft = await Receipts.UnconfirmAsync(gr.Id, new UnconfirmDocumentRequest(receipt.UpdatedAt), "lee", None);
        receiptDraft.ConfirmStatus.Should().Be("DR");
    }
}
