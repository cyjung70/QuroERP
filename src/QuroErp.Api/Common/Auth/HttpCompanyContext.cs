using QuroErp.Application.Common.Auth;

namespace QuroErp.Api.Common.Auth;

/// <summary>Reads the company claim of the authenticated request. Authentication already refused a request without it (401 AUTH-006).</summary>
internal sealed class HttpCompanyContext(IHttpContextAccessor accessor) : ICompanyContext
{
    public long CompanyId =>
        (accessor.HttpContext ?? throw new InvalidOperationException("There is no HTTP request, so there is no company."))
        .User.GetCompanyId() ?? throw new InvalidOperationException("The request has no company claim.");

    public long? CompanyIdOrNull => accessor.HttpContext?.User.GetCompanyId();
}
