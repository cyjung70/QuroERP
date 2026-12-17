using FluentAssertions;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.SalesOrders;

/// <summary>Draft sales orders (TASK-CORE-112, document-state.md, BC-BR-601~604).</summary>
public partial class SalesOrderServiceTests
{
    [DatabaseFact, Trait("Id", "BC-UT-601"), Trait("Id", "BC-UT-602"), Trait("Id", "BC-UT-604")]
    public async Task Draft_WithAnEmptyQtyAndPrice_IsSaved_AndStaysADraft_WhileAScreenSaveConfirms()
    {
        var m = await MastersAsync();

        var draft = await Service.CreateAsync(Request(m, Line(m.Item, qty: 0m, price: 0m)) with { Draft = true }, "kim", None);
        var saved = await Service.UpdateAsync(draft.Id, Saved(draft, [.. Keep(draft), Line(m.Item, qty: 2m)]), "lee", None);
        var screen = await Service.CreateAsync(Request(m, Line(m.Item)), "kim", None);

        (draft.ConfirmStatus, draft.TotSoAmt).Should().Be(("DR", 0m));
        (saved.ConfirmStatus, saved.Lines.Count).Should().Be(("DR", 2));
        screen.ConfirmStatus.Should().Be("CF");
        (await Service.SearchAsync(new(draft.SoNo, m.Customer, null, null, null), None)).Single().ConfirmStatus.Should().Be("DR");
    }
}
