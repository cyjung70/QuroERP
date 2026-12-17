using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.SupplierInvoices;

/// <summary>Draft supplier invoices and the draft receipts an invoice names (TASK-CORE-112, BC-BR-601~604).</summary>
public partial class SupplierInvoiceServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-603")]
    public async Task AnInvoice_RefusesTheLinesOfADraftReceipt_WhichTheOpenListLeavesOut()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 5m));
        await ExecuteAsync("UPDATE mm_goods_receipt SET confirm_status = 'DR' WHERE id = @Id", gr.Id);

        var act = () => Service.CreateAsync(Request(m, "D-" + gr.GrNo, Match(gr.Lines[0])), "kim", None);

        var error = (await act.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args.Single()).Should().Be((DocumentConfirmRules.DraftReferencedCode, (object)gr.GrNo));
        (await Service.OpenReceiptLinesAsync(m.Vendor, null, null, None)).Should().NotContain(l => l.GoodsReceiptId == gr.Id);
    }

    [DatabaseFact, Trait("Id", "BC-UT-602"), Trait("Id", "BC-UT-604")]
    public async Task Draft_WithAnEmptyPrice_IsOpen_WithoutInvoicedQtyVarianceOrEvent()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 5m));

        var draft = await Service.CreateAsync(
            Request(m, "D-" + gr.GrNo, Match(gr.Lines[0], 2m) with { Prc = 0m }) with { Draft = true }, "kim", None);

        (draft.ConfirmStatus, draft.Status, draft.TotAmt).Should().Be(("DR", "OP", 0m));
        (await CountAsync("SELECT count(*) FROM mm_goods_receipt_line WHERE id = @Id AND invoiced_qty = 0", gr.Lines[0].Id)).Should().Be(1);
        (await MovementsAsync(draft.InvoiceNo)).Should().BeEmpty();
        (await db.OutboxAsync("VI", draft.Id)).Should().BeEmpty();

        await Service.DeleteAsync(draft.Id, draft.UpdatedAt, "lee", None);
        (await CountAsync("SELECT count(*) FROM mm_supplier_invoice WHERE id = @Id", draft.Id)).Should().Be(0);
    }
}
