using System.Security.Claims;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Common.Auth;

/// <summary>The client type of a request other than login (BC-BR-018). For logs only, never for permissions.</summary>
public static class ClientTypeResolver
{
    /// <summary>
    /// A known X-Client-Type header first; otherwise API for an API key caller, the client type claim of a user token, and WEB.
    /// Call it after authentication.
    /// </summary>
    public static string Resolve(HttpContext context)
    {
        var header = ClientTypes.Parse(context.Request.Headers[AuthRoutes.ClientTypeHeader].ToString());
        if (header is not null)
        {
            return header;
        }
        if (context.User.Identity is { IsAuthenticated: true, AuthenticationType: AuthenticationSetup.ApiKeyScheme })
        {
            return ClientTypes.Api;
        }
        return ClientTypes.Resolve(context.User.FindFirstValue(AuthClaims.ClientType));
    }
}
