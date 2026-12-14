using FluentAssertions;
using QuroErp.Domain.Bc.Carts;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Tests.Bc.Carts;

/// <summary>Cart add rules (BC-UC-017, SD-BR-602, SD-BR-603).</summary>
public class CartRulesTests
{
    [Theory, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("-1.5")]
    public void EnsureQty_ZeroNegativeOrMissing_ThrowsSdE602WithTheGroup(string? qty)
    {
        var act = () => CartRules.EnsureQty("BOLT", qty is null ? null : decimal.Parse(qty, System.Globalization.CultureInfo.InvariantCulture));

        act.Should().Throw<DomainException>().Where(e => e.Code == "SD-E-602" && (string)e.Args[0] == "BOLT");
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void EnsureQty_OverZero_ReturnsIt()
    {
        CartRules.EnsureQty("BOLT", 0.5m).Should().Be(0.5m);
    }

    [Theory, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    [InlineData("R")]
    [InlineData("")]
    [InlineData(null)]
    public void PickItem_PlatingROrNone_InUse_IsPicked(string? plating)
    {
        var item = CartRules.PickItem("BOLT", [new(2, "BOLTG", "G", "Y"), new(1, "BOLT", plating, "Y")]);

        item.Id.Should().Be(1);
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void PickItem_OnlyOtherPlatingOrNotInUse_ThrowsSdE602()
    {
        var act = () => CartRules.PickItem("BOLT", [new(2, "BOLTG", "G", "Y"), new(1, "BOLT", "R", "N")]);

        act.Should().Throw<DomainException>().Where(e => e.Code == "SD-E-602" && (string)e.Args[0] == "BOLT");
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void PickItem_NoItems_ThrowsSdE602_WithAnEmptyArgForNoGroup()
    {
        var act = () => CartRules.PickItem(null, []);

        act.Should().Throw<DomainException>().Where(e => e.Code == "SD-E-602" && (string)e.Args[0] == "");
    }

    [Fact, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    public void PickItem_TwoCandidates_TakesTheFirstByItemCode()
    {
        var item = CartRules.PickItem("BOLT", [new(3, "BOLT2", "R", "Y"), new(4, "BOLT1", null, "Y")]);

        item.Id.Should().Be(4);
    }

    [Theory, Trait("Id", "SD-UT-602"), Trait("Rule", "SD-BR-602")]
    [InlineData(" bolt ", "BOLT")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void NormalizeItemGroupCd_TrimsAndUpperCases(string? sent, string? expected)
    {
        CartRules.NormalizeItemGroupCd(sent).Should().Be(expected);
    }

    [Theory, Trait("Id", "SD-UT-603"), Trait("Rule", "SD-BR-603")]
    [InlineData(null, 1)]
    [InlineData(1, 2)]
    [InlineData(7, 8)]
    public void NextSeq_IsTheHighestPlusOne(int? max, int expected)
    {
        CartRules.NextSeq(max).Should().Be(expected);
    }
}
