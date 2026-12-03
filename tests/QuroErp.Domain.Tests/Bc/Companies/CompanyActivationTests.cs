using FluentAssertions;
using QuroErp.Domain.Bc.Companies;

namespace QuroErp.Domain.Tests.Bc.Companies;

/// <summary>Which company a system admin may deactivate (TASK-CORE-103, BC-BR-323).</summary>
public class CompanyActivationTests
{
    private static readonly CompanyState Main = new(1, "MAIN", true, true);
    private static readonly CompanyState Korea = new(2, "KRCO", true, true);
    private static readonly CompanyState Us = new(3, "USCO", true, false);

    [Fact, Trait("Id", "CORE-103-UT-02"), Trait("Rule", "BC-BR-323")]
    public void AnotherCompany_CanBeDeactivated_WhileAnActiveCompanyWithASystemAdminRemains()
    {
        CompanyActivation.CanDeactivate(Us, Main.Id, [Main, Korea, Us]).Should().BeTrue();
        CompanyActivation.CanDeactivate(Korea, Main.Id, [Main, Korea, Us]).Should().BeTrue();
    }

    [Fact, Trait("Id", "CORE-103-UT-02"), Trait("Rule", "BC-BR-323")]
    public void TheSignedInCompany_CannotBeDeactivated()
    {
        CompanyActivation.CanDeactivate(Main, Main.Id, [Main, Korea, Us]).Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-103-UT-02"), Trait("Rule", "BC-BR-323")]
    public void TheLastActiveCompanyWithASystemAdmin_CannotBeDeactivated()
    {
        // Korea's system admin is the only one left in use: Main is not in use and Us has none
        var inactiveMain = Main with { Active = false };

        CompanyActivation.CanDeactivate(Korea, Us.Id, [inactiveMain, Korea, Us]).Should().BeFalse();
    }
}
