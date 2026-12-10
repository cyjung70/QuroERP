namespace QuroErp.Application.Common.Auth;

/// <summary>
/// The company of the current request (security.md "회사 격리"). It comes from authentication only: the token's company claim,
/// or the company of the API key. Request bodies, paths and queries never set it (api.md "회사 문맥").
/// </summary>
/// <remarks>Request scoped. Repositories put <c>company_id = @CompanyId</c> on every company table (database.md "회사 키").</remarks>
public interface ICompanyContext
{
    /// <summary>bc_company.id of the signed-in company. Throws when the request has no company (not authenticated).</summary>
    long CompanyId { get; }

    /// <summary>
    /// bc_company.id of the signed-in company, or null when the request has none yet (the sign-in request). Only for code that
    /// also runs before sign-in, such as the business clock (TASK-CORE-091).
    /// </summary>
    long? CompanyIdOrNull => CompanyId;
}
