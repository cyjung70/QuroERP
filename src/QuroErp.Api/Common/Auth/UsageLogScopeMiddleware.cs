using QuroErp.Application.Common.Auth;

namespace QuroErp.Api.Common.Auth;

/// <summary>
/// Adds edition, license_state and client_type to the log scope of each API request (login.md "에디션·클라이언트 구분 코드",
/// BC-BR-019). Runs after authentication so an API key caller is known. No table: the structured log keeps them.
/// </summary>
public sealed class UsageLogScopeMiddleware(RequestDelegate next, ILogger<UsageLogScopeMiddleware> logger)
{
    public const string EditionProperty = "edition";
    public const string LicenseStateProperty = "license_state";
    public const string ClientTypeProperty = "client_type";

    public async Task InvokeAsync(HttpContext context, IEditionInfo edition, ILicenseStateProvider license)
    {
        using (logger.BeginScope(Properties(context, edition, license)))
        {
            await next(context);
        }
    }

    /// <summary>The three request properties: the server's edition and license state now, and the request's client type.</summary>
    public static IReadOnlyDictionary<string, object> Properties(HttpContext context, IEditionInfo edition, ILicenseStateProvider license) =>
        new Dictionary<string, object>
        {
            [EditionProperty] = edition.Edition,
            [LicenseStateProperty] = license.LicenseState,
            [ClientTypeProperty] = ClientTypeResolver.Resolve(context),
        };
}
