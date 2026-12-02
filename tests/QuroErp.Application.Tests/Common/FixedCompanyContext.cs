using QuroErp.Application.Common.Auth;

namespace QuroErp.Application.Tests.Common;

/// <summary>The signed-in company of a test.</summary>
public sealed class FixedCompanyContext(long companyId = 1) : ICompanyContext
{
    public long CompanyId { get; } = companyId;
}
