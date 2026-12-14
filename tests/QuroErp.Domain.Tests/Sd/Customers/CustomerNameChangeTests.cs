using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Domain.Tests.Sd.Customers;

/// <summary>The customer name change rules (BC-UC-016, SD-BR-310~312 with SD-BR-302).</summary>
public class CustomerNameChangeTests
{
    [Fact, Trait("Id", "SD-UT-302"), Trait("Id", "SD-UT-310")]
    public void NewName_IsTrimmedAndUpperCase()
    {
        CustomerNameChange.NewName("ACME", "  acme west ").Should().Be("ACME WEST");
    }

    [Theory, Trait("Id", "SD-UT-310"), Trait("Id", "BC-UC-016-T03")]
    [InlineData("ACME", null, CustomerNameChange.NewNameField)]
    [InlineData("ACME", "   ", CustomerNameChange.NewNameField)]
    [InlineData("ACME", " acme ", CustomerNameChange.NewNameField)]
    [InlineData(null, "ACME WEST", CustomerNameChange.CustomerIdField)]
    public void AMissingCustomer_ABlankName_OrTheSameName_IsRefused(string? current, string? newName, string field)
    {
        var refused = FluentActions.Invoking(() => CustomerNameChange.NewName(current, newName)).Should().Throw<DomainException>().Which;

        (refused.Code, refused.Args[0]).Should().Be((CustomerNameChange.InvalidCode, (object)field));
    }

    [Fact, Trait("Id", "SD-UT-310")]
    public void ANameOverTheMaximumLength_IsRefused()
    {
        FluentActions.Invoking(() => CustomerNameChange.NewName("ACME", new string('a', Customer.NameMaxLength + 1)))
            .Should().Throw<DomainException>().Which.Code.Should().Be(Customer.InvalidTextCode);
        CustomerNameChange.NewName("ACME", new string('a', Customer.NameMaxLength)).Should().HaveLength(Customer.NameMaxLength);
    }

    [Fact, Trait("Id", "SD-UT-311"), Trait("Id", "SD-UT-312")]
    public void TheMode_IsRenameWithoutATargetCustomer_AndMergeWithOne()
    {
        CustomerNameChange.ModeOf(null).Should().Be(CustomerNameChange.Rename);
        CustomerNameChange.ModeOf(42).Should().Be(CustomerNameChange.Merge);
    }

    [Theory, Trait("Id", "SD-UT-313"), Trait("Id", "BC-UC-016-T05")]
    [InlineData(null, "RENAME", null, true)]
    [InlineData(42L, "MERGE", 42L, true)]
    [InlineData(42L, "RENAME", null, false)]
    [InlineData(null, "MERGE", 42L, false)]
    [InlineData(42L, "MERGE", 43L, false)]
    [InlineData(42L, "MERGE", null, false)]
    [InlineData(null, "RENAME", 42L, false)]
    [InlineData(null, null, null, false)]
    [InlineData(42L, null, 42L, false)]
    public void TheChange_IsAsConfirmed_OnlyWithTheSameModeAndTargetCustomer(
        long? targetId, string? expectedMode, long? expectedTargetId, bool confirmed)
    {
        CustomerNameChange.IsAsConfirmed(targetId, expectedMode, expectedTargetId).Should().Be(confirmed);
    }
}
