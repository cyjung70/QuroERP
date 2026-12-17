using FluentAssertions;
using QuroErp.Domain.Common;

namespace QuroErp.Domain.Tests.Common;

/// <summary>Draft and confirmed documents (document-state.md, BC-BR-601, BC-BR-603).</summary>
public class DocumentConfirmTests
{
    [Theory, Trait("Id", "BC-UT-601"), Trait("Rule", "BC-BR-601")]
    [InlineData(true, "DR")]
    [InlineData(false, "CF")]
    [InlineData(null, "CF")]
    public void ANewDocument_IsADraftOnlyWhenTheRequestAsks(bool? draft, string expected) =>
        ConfirmStatus.ForNew(draft).Should().Be(expected);

    [Fact, Trait("Id", "BC-UT-603"), Trait("Rule", "BC-BR-603")]
    public void TheNextStep_RefusesADraft_WithItsNumber()
    {
        var act = () => DocumentConfirmRules.EnsureNoDraft(["SO2611000003", "SO2611000007"]);

        var error = act.Should().Throw<DomainException>().Which;
        error.Code.Should().Be("BC-E-604");
        error.Args.Should().Equal("SO2611000003");
    }

    [Fact, Trait("Id", "BC-UT-603"), Trait("Rule", "BC-BR-603")]
    public void TheNextStep_TakesConfirmedDocuments() =>
        FluentActions.Invoking(() => DocumentConfirmRules.EnsureNoDraft([])).Should().NotThrow();
}
