using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.SalesOrders;

/// <summary>Draft sales orders (TASK-CORE-112, BC-BR-601).</summary>
public partial class SalesOrderServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-601"), Trait("Id", "BC-UT-604"), Trait("Rule", "BC-BR-601")]
    public async Task DraftOrder_SavesWithAZeroQtyAndPrice_StaysADraftOnEdit_AndAScreenSaveIsConfirmed()
    {
        var m = await MastersAsync();

        // A screen save refuses a zero qty; a draft keeps it
        var refused = () => Service.CreateAsync(Request(m, Line(m.Item, qty: 0m, price: 0m)), "kim", None);
        await refused.Should().ThrowAsync<DomainException>();
        var draft = await Service.CreateAsync(Request(m, Line(m.Item, qty: 0m, price: 0m)) with { Draft = true }, "kim", None);
        draft.ConfirmStatus.Should().Be("DR");
        draft.Lines.Single().SoQty.Should().Be(0m);
        (await Service.SearchAsync(new(draft.SoNo, m.Customer, null, SoDt, SoDt), None))
            .Should().ContainSingle(s => s.Id == draft.Id && s.ConfirmStatus == "DR");

        var edited = await Service.UpdateAsync(draft.Id, Saved(draft, Keep(draft)) with { Remarks = "draft" }, "lee", None);
        (edited.ConfirmStatus, edited.Remarks).Should().Be(("DR", "draft"));
        (await QueryAsync<(string, DateTime?)>(
                "SELECT confirm_status, confirmed_at FROM sd_sales_order WHERE id = @Id", new { draft.Id }))
            .Single().Should().Be(("DR", (DateTime?)null));

        (await Service.CreateAsync(Request(m, Line(m.Item)), "kim", None)).ConfirmStatus.Should().Be("CF");
    }
}
