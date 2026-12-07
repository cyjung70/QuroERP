using Microsoft.AspNetCore.Components.Authorization;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Tests;

/// <summary>
/// Screen access for screen tests without an API: the test authorization's admin role writes on every screen. The real
/// <see cref="ScreenAccess"/> asks the API (BC-BR-214) and has its own tests (Screens/ScreenAccessTests).
/// </summary>
public sealed class RoleScreenAccess(AuthenticationStateProvider authentication) : IScreenAccess
{
    private const string AdminRole = "admin";

    public async Task<bool> CanWriteAsync(string screenPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(screenPath);
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        return user.Identities.Any(identity => identity.HasClaim(identity.RoleClaimType, AdminRole));
    }

    public async Task<bool> IsSystemAdminAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User.HasClaim(WebAuthClaims.SystemAdmin, "true");
}
