using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using QuroErp.Api.Common.Auth;

namespace QuroErp.Api.Mcp;

/// <summary>
/// Requests per minute on /mcp per user, or per API key (BC-BR-696). Its own partitions, apart from the /api/auth/* limit.
/// Over the limit: 429 ProblemDetails BC-E-691. The REST calls the tools make are not limited again.
/// </summary>
public sealed class McpRateLimiterPolicy(IOptions<McpOptions> options) : IRateLimiterPolicy<string>
{
    public const string Name = "mcp";

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => WriteRejectionAsync;

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        var key = PartitionKey(httpContext);
        if (key is null)
        {
            // Not signed in: authorization answers 401 AUTH-006 next, before any MCP work
            return RateLimitPartition.GetNoLimiter("");
        }
        var permits = Math.Max(1, options.Value.PermitPerMinute);
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    }

    /// <summary>"key:{company}:{client code}" for an API key caller, "user:{company}:{user id}" for a user token, null otherwise.</summary>
    public static string? PartitionKey(HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user.Identity?.IsAuthenticated != true || user.GetCompanyId() is not { } companyId)
        {
            return null;
        }
        var company = companyId.ToString(CultureInfo.InvariantCulture);
        if (user.Identity.AuthenticationType == AuthenticationSetup.ApiKeyScheme)
        {
            return $"key:{company}:{user.FindFirst(AuthClaims.Name)?.Value}";
        }
        return user.FindFirst(AuthClaims.Subject)?.Value is { Length: > 0 } subject ? $"user:{company}:{subject}" : null;
    }

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = "60";
        var message = http.RequestServices.GetRequiredService<IStringLocalizer<ApiResource>>()[McpOptions.TooManyRequestsCode].Value;
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = message,
            Detail = message,
            Extensions = { ["code"] = McpOptions.TooManyRequestsCode, ["args"] = Array.Empty<object>() },
        };
        await http.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(
            new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem });
    }
}
