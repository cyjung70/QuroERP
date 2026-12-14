using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.SetItems;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Tests.Bc.SetItems;

/// <summary>Set item composition rules (BC-UC-013, SD-BR-501~505, SD-BR-513, MM-BR-361).</summary>
public class SetItemRulesTests
{
    // SD quantities have 2 decimals
    private static readonly DecimalPolicy Decimals = new(
        "US", [new DecimalSetting("SD", 2, RoundingMode.HalfUp)], [new CountryDecimal("US", "SD", 2)], new Dictionary<string, string?>());

    private static readonly SetItemCandidate Kit = new(1, "KIT", "Kit", "KIT", "Y", false);
    private static readonly SetItemCandidate Set = new(3, "ASM", "Assembled set", "SET", "Y", false);
    private static readonly SetItemCandidate Part = new(2, "BOLT", "Bolt", "INVENTORY", "Y", false);

    private static DomainException ErrorOf(Action act) => act.Should().Throw<DomainException>().Which;

    [Fact, Trait("Id", "SD-UT-501"), Trait("Rule", "SD-BR-501")]
    public void Parent_MustBeAKitOrSetItemInUse()
    {
        SetItemRules.EnsureSet("KIT", Kit).Should().Be(Kit);
        SetItemRules.EnsureSet("ASM", Set).Should().Be(Set);

        foreach (var item in new SetItemCandidate?[] { null, Part, Part with { ItemType = "SERVICE" }, Kit with { ValidFlag = "N" }, Set with { ValidFlag = "N" } })
        {
            var error = ErrorOf(() => SetItemRules.EnsureSet("KIT", item));
            (error.Code, error.Args).Should().BeEquivalentTo((SetItemRules.SetCode, new object[] { "KIT" }));
        }
    }

    [Fact, Trait("Id", "SD-UT-502"), Trait("Rule", "SD-BR-502")]
    public void Component_MustBeAnInventoryItemInUse_SoNoServiceAndNoKitOrSetInside()
    {
        SetItemRules.EnsureComponent("BOLT", Part).Should().Be(Part);

        foreach (var item in new SetItemCandidate?[] { null, Kit, Set, Part with { ItemType = "SERVICE" }, Part with { ValidFlag = "N" } })
        {
            ErrorOf(() => SetItemRules.EnsureComponent("BOLT", item)).Code.Should().Be(SetItemRules.ComponentCode);
        }
    }

    [Fact, Trait("Id", "MM-UT-361"), Trait("Rule", "MM-BR-361")]
    public void Component_LotManaged_IsAllowed()
    {
        var lotPart = Part with { LotManaged = true };

        SetItemRules.EnsureComponent("BOLT", lotPart).Should().Be(lotPart);
    }

    [Fact, Trait("Id", "SD-UT-513"), Trait("Rule", "SD-BR-513")]
    public void GoodsReceipt_OfASet_IsSdE513()
    {
        var error = ErrorOf(() => SetItemRules.EnsureNotReceived("SET", 2));
        (error.Code, error.Args).Should().BeEquivalentTo((SetItemRules.PurchaseCode, new object[] { 2 }));

        foreach (var type in new[] { "INVENTORY", "SERVICE", "KIT", null })
        {
            var act = () => SetItemRules.EnsureNotReceived(type, 1);
            act.Should().NotThrow();
        }
    }

    [Theory, Trait("Id", "SD-UT-503"), Trait("Rule", "SD-BR-503")]
    [InlineData(0)]
    [InlineData(-1)]
    public void Qty_NotAboveZero_IsSdE503(decimal qty)
    {
        ErrorOf(() => SetItemRules.EnsureQty("BOLT", qty, Decimals)).Code.Should().Be(SetItemRules.QtyCode);
    }

    [Fact, Trait("Id", "SD-UT-503")]
    public void Qty_FollowsTheSdQuantityDecimals()
    {
        var act = () => SetItemRules.EnsureQty("BOLT", 1.25m, Decimals);
        act.Should().NotThrow();

        ErrorOf(() => SetItemRules.EnsureQty("BOLT", 1.255m, Decimals)).Code.Should().Be(DecimalPolicy.TooManyDecimalsCode);
    }

    [Fact, Trait("Id", "SD-UT-504"), Trait("Rule", "SD-BR-504")]
    public void Unique_EachComponentOnceInTheSet()
    {
        var act = () => SetItemRules.EnsureUnique(["A", "B"]);
        act.Should().NotThrow();

        var error = ErrorOf(() => SetItemRules.EnsureUnique(["A", "B", "A"]));
        (error.Code, error.Args).Should().BeEquivalentTo((SetItemRules.DuplicateCode, new object[] { "A" }));
    }

    [Fact, Trait("Id", "SD-UT-505"), Trait("Rule", "SD-BR-505")]
    public void NextSeqs_FollowTheLargestSequenceInOrder()
    {
        SetItemRules.NextSeqs(0, 2).Should().Equal(1, 2);
        SetItemRules.NextSeqs(7, 3).Should().Equal(8, 9, 10);
        SetItemRules.NextSeqs(7, 0).Should().BeEmpty();
    }

    [Theory, Trait("Id", "SD-UT-501")]
    [InlineData(" kit ", "KIT")]
    [InlineData("KIT", "KIT")]
    public void Code_IsTrimmedUpperCase_EmptyIsRequired(string input, string expected)
    {
        SetItemRules.NormalizeCode(input, "itemCd").Should().Be(expected);
        ErrorOf(() => SetItemRules.NormalizeCode(" ", "itemCd")).Code.Should().Be(SetItemRules.RequiredCode);
    }

    [Theory, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    [InlineData(" kit ", "KIT")]
    [InlineData("Ki", "KI")]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    public void DownloadCondition_IsTheTrimmedUpperCaseSetCodeStart_EmptyListsEverySet(string? input, string? expected) =>
        SetItemRules.NormalizePrefix(input).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public void Download_ListsKitAndSetParentsOnly()
    {
        SetItemRules.DownloadTypes.Should().BeEquivalentTo(["KIT", "SET"]);
        SetItemRules.DownloadTypes.Should().OnlyContain(t => SetItemRules.IsParentType(t));
    }

    [Theory, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    [InlineData(1, 50, 0, 50)]
    [InlineData(3, 20, 40, 20)]
    [InlineData(0, 0, 0, 1)]
    [InlineData(2, 9999, 500, 500)]
    [InlineData(int.MaxValue, 500, int.MaxValue, 500)]
    public void DownloadPage_StartsAt1_AndSizeIs1To500(int page, int size, int offset, int limit) =>
        SetItemRules.PageOf(page, size, 500).Should().Be((offset, limit));
}
