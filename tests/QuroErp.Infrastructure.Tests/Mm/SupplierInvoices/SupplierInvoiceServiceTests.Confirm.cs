using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Posting;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Mm.SupplierInvoices;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Posting;

namespace QuroErp.Infrastructure.Tests.Mm.SupplierInvoices;

/// <summary>Confirming draft supplier invoices (TASK-CORE-113, BC-BR-605·606).</summary>
public partial class SupplierInvoiceServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-605"), Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-605"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_ConfirmsTheInvoiceWithARefNo_KeepsTheOneWithoutADraft_AndAConfirmedOneIsBcE601()
    {
        var m = await MastersAsync();
        var gr = await ReceiveAsync(m, (m.Item, 4m), (m.Item, 2m));
        var withRef = await Service.CreateAsync(Request(m, "cf-1", Match(gr.Lines[0])) with { Draft = true }, "kim", None);
        var withoutRef = await Service.CreateAsync(Request(m, "", Match(gr.Lines[1])) with { Draft = true }, "kim", None);

        var response = await Service.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(withRef.Id, withRef.UpdatedAt), new(withoutRef.Id, withoutRef.UpdatedAt)]), "lee", None);

        response.Results.Select(r => (r.Id, r.Ok)).Should().Equal((withRef.Id, true), (withoutRef.Id, false));
        var confirmed = await Service.GetAsync(withRef.Id, None);
        (confirmed.InvoiceNo, confirmed.ConfirmStatus, confirmed.BalAmt).Should().Be((withRef.InvoiceNo, "CF", withRef.TotAmt));
        (await Service.GetAsync(withoutRef.Id, None)).ConfirmStatus.Should().Be("DR");
        (await Receipts.GetAsync(gr.Id, None)).Lines.Select(l => l.InvoicedQty).Should().Equal(4m, 0m);
        (await db.OutboxAsync("VI", withRef.Id)).Select(e => e.EventType).Should().Equal(PostingEventTypes.SupplierInvoicePosted);
        (await db.OutboxAsync("VI", withoutRef.Id)).Should().BeEmpty();

        var again = () => Service.ConfirmAsync(withRef.Id, new ConfirmSupplierInvoiceRequest(confirmed.UpdatedAt), "lee", None);
        (await again.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
        // BC-TS-010: the same request again, with its old version, is told the status before the version
        var sameRequest = () => Service.ConfirmAsync(withRef.Id, new ConfirmSupplierInvoiceRequest(withRef.UpdatedAt), "lee", None);
        (await sameRequest.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
    }
}
