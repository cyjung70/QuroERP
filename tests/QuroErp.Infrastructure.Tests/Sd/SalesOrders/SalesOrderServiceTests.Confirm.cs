using FluentAssertions;
using QuroErp.Application.Common;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.SalesOrders;

/// <summary>Confirming draft sales orders (TASK-CORE-113, BC-BR-605·606).</summary>
public partial class SalesOrderServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-605"), Trait("Id", "BC-UT-606"), Trait("Rule", "BC-BR-605"), Trait("Rule", "BC-BR-606")]
    public async Task ConfirmMany_ConfirmsTheCompleteOrder_KeepsTheZeroQtyOrderADraft_AndAConfirmedOrderIsBcE601()
    {
        var m = await MastersAsync();
        var complete = await Service.CreateAsync(Request(m, Line(m.Item, qty: 3m, price: 50m)) with { Draft = true }, "kim", None);
        var zero = await Service.CreateAsync(Request(m, Line(m.Item, qty: 0m, price: 0m)) with { Draft = true }, "kim", None);

        var response = await Service.ConfirmManyAsync(
            new ConfirmDocumentsRequest([new(complete.Id, complete.UpdatedAt), new(zero.Id, zero.UpdatedAt)]), "lee", None);

        response.Results.Select(r => (r.Id, r.Ok)).Should().Equal((complete.Id, true), (zero.Id, false));
        var confirmed = await Service.GetAsync(complete.Id, None);
        (confirmed.SoNo, confirmed.ConfirmStatus, confirmed.TotSoAmt).Should().Be((complete.SoNo, "CF", complete.TotSoAmt));
        confirmed.Lines.Select(l => (l.SoQty, l.SoPrc)).Should().Equal((3m, 50m));
        (await QueryAsync<(string, string)>("SELECT confirm_status, confirmed_by FROM sd_sales_order WHERE id = @Id", new { complete.Id }))
            .Single().Should().Be(("CF", "lee"));
        (await Service.GetAsync(zero.Id, None)).ConfirmStatus.Should().Be("DR");

        var again = () => Service.ConfirmAsync(complete.Id, new ConfirmSalesOrderRequest(confirmed.UpdatedAt), "lee", None);
        (await again.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
        // BC-TS-010: the same request again, with its old version, is told the status before the version
        var sameRequest = () => Service.ConfirmAsync(complete.Id, new ConfirmSalesOrderRequest(complete.UpdatedAt), "lee", None);
        (await sameRequest.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(DocumentConfirmStatus.AlreadyConfirmedCode);
    }
}
