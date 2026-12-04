using System.Data;
using QuroErp.Domain.Bc.Companies;

namespace QuroErp.Application.Common.Auth;

/// <summary>
/// Checks that the signed-in user is a system admin (BC-BR-322). It reads the user's flag inside the caller's transaction, so a
/// token issued before a change cannot carry a stale answer. Screen permission (Full Access) is checked separately; both are needed.
/// </summary>
public sealed class SystemAdminGuard(IAppUserRepository users)
{
    /// <exception cref="ForbiddenException">BC-E-322 when the user is not a system admin.</exception>
    public async Task EnsureAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(appUserId, companyId, transaction, cancellationToken);
        if (user is not { IsSystemAdmin: true })
        {
            throw new ForbiddenException(CompanyActivation.NotSystemAdminCode);
        }
    }
}
