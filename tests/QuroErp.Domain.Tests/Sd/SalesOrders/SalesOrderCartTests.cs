using FluentAssertions;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Domain.Tests.Sd.SalesOrders;

/// <summary>Cart lines on a sales order (SD-UC-002 basic flow 4, SD-BR-011, SD-BR-601).</summary>
public class SalesOrderCartTests
{
    private const long Me = 7;
    private const long Other = 16;

    private static readonly Dictionary<long, string?> ValidFlags = new() { [1] = "Y", [2] = null, [3] = "N" };

    [Fact, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public void Pick_TakesOnlyMyLines_OfTheCartNumber_InCartAndSeqOrder()
    {
        SalesOrderCartItem[] cart =
        [
            new(10, Me, 2, 1, 1, 4m),
            new(11, Me, 1, 2, 2, 2m),
            new(12, Me, 1, 1, 1, 5m),
            new(13, Other, 1, 3, 1, 9m),
        ];

        SalesOrderCart.Pick(cart, Me, null, ValidFlags).Lines.Select(l => l.Id).Should().Equal(12, 11, 10);
        SalesOrderCart.Pick(cart, Me, 1, ValidFlags).Lines.Select(l => l.Id).Should().Equal(12, 11);
        SalesOrderCart.Pick(cart, Other, 1, ValidFlags).Lines.Select(l => l.Id).Should().Equal(13);
    }

    [Fact, Trait("Id", "SD-UT-601")]
    public void Pick_SkipsLinesWhoseItemIsGoneOrNotInUse()
    {
        SalesOrderCartItem[] cart = [new(10, Me, 1, 1, 3, 1m), new(11, Me, 1, 2, null, 1m), new(12, Me, 1, 3, 99, 1m), new(13, Me, 1, 4, 2, 1m)];

        var (lines, skipped) = SalesOrderCart.Pick(cart, Me, 1, ValidFlags);

        lines.Select(l => l.Id).Should().Equal(13);
        skipped.Select(s => (s.Item.Id, s.Reason)).Should().Equal(
            (10, SalesOrderLineFile.NotInUseReason), (11, SalesOrderLineFile.NotFoundReason), (12, SalesOrderLineFile.NotFoundReason));
    }

    [Fact, Trait("Id", "SD-UT-011"), Trait("Rule", "SD-BR-011")]
    public void ItemsToClear_AreTheCartLinesOfNewLines_EachOnce()
    {
        (long?, long?)[] lines = [(null, 5), (null, null), (40, 6), (null, 5), (null, 8)];

        SalesOrderCart.ItemsToClear(lines).Should().Equal(5, 8);
    }

    [Fact, Trait("Id", "SD-UT-011")]
    public void ItemsToClear_WithoutCartLines_IsEmpty()
    {
        SalesOrderCart.ItemsToClear([(null, null), (3, null)]).Should().BeEmpty();
    }
}
