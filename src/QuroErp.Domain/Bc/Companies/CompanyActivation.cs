namespace QuroErp.Domain.Bc.Companies;

/// <summary>A company as deactivation sees it: in use or not, and whether one of its users is a system admin (BC-BR-322).</summary>
public sealed record CompanyState(long Id, string CompanyCode, bool Active, bool HasSystemAdmin);

/// <summary>
/// Work that spans every company is the system admin's (BC-BR-322): saving the shared security settings (BC-BR-309) and
/// deactivating or activating a company (BC-BR-323).
/// </summary>
public static class CompanyActivation
{
    /// <summary>The signed-in user is not a system admin (403).</summary>
    public const string NotSystemAdminCode = "BC-E-322";

    /// <summary>The signed-in company or the last active company with a system admin cannot be deactivated (400). Arg: company code.</summary>
    public const string CannotDeactivateCode = "BC-E-323";

    /// <summary>
    /// BC-BR-323: the signed-in company cannot be deactivated, and another active company with a system admin must remain, so someone
    /// can still activate companies again.
    /// </summary>
    public static bool CanDeactivate(CompanyState target, long signedInCompanyId, IEnumerable<CompanyState> companies)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(companies);
        return target.Id != signedInCompanyId && companies.Any(c => c.Id != target.Id && c.Active && c.HasSystemAdmin);
    }
}
