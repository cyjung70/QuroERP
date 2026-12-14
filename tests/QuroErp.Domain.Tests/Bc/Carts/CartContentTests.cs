using FluentAssertions;
using QuroErp.Domain.Bc.Carts;

namespace QuroErp.Domain.Tests.Bc.Carts;

/// <summary>Cart content rules (BC-UC-020): my own cart only (SD-BR-601), by cart number or all, in a fixed order (SD-BR-605).</summary>
public class CartContentTests
{
    private const long Me = 7;
    private const long Other = 8;

    private static readonly CartLine[] Lines =
    [
        new(Me, 2, 1, 10, "BOLT", "Hex Bolt", 1m),
        new(Me, 1, 3, 11, "NUT", "Nut", 3m),
        new(Me, 1, 1, 12, "WASHER", "Washer", 5m),
        new(Me, 1, 2, 11, "NUT", "Nut", 2m),
        new(Me, 1, 4, null, null, null, 9m),
        new(Other, 1, 1, 10, "BOLT", "Hex Bolt", 7m),
    ];

    [Fact, Trait("Id", "SD-UT-601"), Trait("Id", "BC-UC-020-T01"), Trait("Rule", "SD-BR-601")]
    public void Rows_AreOnlyTheUsersOwnLines()
    {
        var mine = CartContent.Rows(Lines, Me, null);
        var others = CartContent.Rows(Lines, Other, null);

        mine.Should().HaveCount(5).And.OnlyContain(r => r.Line.AppUserId == Me);
        others.Select(r => r.Line.Qty).Should().Equal(7m);
        CartContent.Rows(Lines, 99, null).Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-605"), Trait("Id", "BC-UC-020-T02"), Trait("Rule", "SD-BR-605")]
    public void Rows_OfACartNumber_OrOfEveryCartNumber()
    {
        CartContent.Rows(Lines, Me, 2).Select(r => (r.Line.CartNo, r.Line.ItemCd)).Should().Equal((2, "BOLT"));
        CartContent.Rows(Lines, Me, 3).Should().BeEmpty();
        CartContent.Rows(Lines, Me, null).Select(r => r.Line.CartNo).Distinct().Should().Equal(1, 2);
    }

    [Fact, Trait("Id", "SD-UT-605"), Trait("Id", "BC-UC-020-T03"), Trait("Rule", "SD-BR-605")]
    public void Rows_AreOrderedByCartItemAndSequence_AndNumberedFromOne()
    {
        var rows = CartContent.Rows(Lines, Me, null);

        // A line whose item no longer exists comes last in its cart
        rows.Select(r => (r.RowNo, r.Line.CartNo, r.Line.ItemCd, r.Line.Seq)).Should().Equal(
            (1, 1, "NUT", 2), (2, 1, "NUT", 3), (3, 1, "WASHER", 1), (4, 1, null, 4), (5, 2, "BOLT", 1));
    }
}
