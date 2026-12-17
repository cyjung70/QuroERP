using FluentAssertions;
using QuroErp.Contracts.Mm.GoodsReceipts;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.SupplierInvoices;

/// <summary>Draft receipts are not open to match, and draft supplier invoices (TASK-CORE-112, BC-BR-601·602·603).</summary>
public partial class SupplierInvoiceServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-602"), Trait("Rule", "BC-BR-602"), Trait("Rule", "BC-BR-603")]
    public async Task DraftReceipt_IsNotOpenToMatch_AndMatchingItsLineIsBcE604()
    {
        var m = await MastersAsync();
        var draft = await Receipts.CreateAsync(
            new SaveGoodsReceiptRequest(
                m.Vendor, GrDt, m.Main, "dn", null, null, null, [new SaveGoodsReceiptLineRequest(null, m.Item, null, null, 4m, 100m, null)], null)
            { Draft = true },
            "kim", None);

        (await Service.OpenReceiptLinesAsync(m.Vendor, "USD", null, None)).Should().NotContain(l => l.GoodsReceiptId == draft.Id);
        var match = () => Service.CreateAsync(Request(m, "inv-d", Match(draft.Lines[0])), "kim", None);
        var error = (await match.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args[0]).Should().Be((DocumentConfirmStatus.DraftPickedCode, (object)draft.GrNo));
    }

    [DatabaseFact, Trait("Id", "BC-UT-601"), Trait("Rule", "BC-BR-601")]
    public async Task DraftInvoice_SavesWithoutARefNo_GivesNoQtyBackToItsReceipt_AndPostsNoEvent()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 4m));

        var draft = await Service.CreateAsync(Request(m, "", Match(gr.Lines[0])) with { Draft = true }, "kim", None);

        (draft.ConfirmStatus, draft.RefNo).Should().Be(("DR", ""));
        (await Receipts.GetAsync(gr.Id, None)).Lines.Single().InvoicedQty.Should().Be(0m);
        (await db.OutboxAsync("VI", draft.Id)).Should().BeEmpty();
        await Service.DeleteAsync(draft.Id, draft.UpdatedAt, "kim", None);
        (await CountAsync("SELECT count(*)::int FROM mm_supplier_invoice WHERE id = @Id", draft.Id)).Should().Be(0);
    }
}
