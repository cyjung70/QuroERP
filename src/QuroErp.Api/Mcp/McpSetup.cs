using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

namespace QuroErp.Api.Mcp;

/// <summary>
/// MCP server inside the Api (mcp-server.md 2장): Streamable HTTP on /mcp without server sessions, tools found in the assembly,
/// the REST API's authentication and default policy, and its own per-minute limit (BC-BR-696).
/// </summary>
public static class McpSetup
{
    /// <summary>Time-out of one REST call a tool makes. Over it the tool answers Common-E-001.</summary>
    public static readonly TimeSpan RestTimeout = TimeSpan.FromSeconds(30);

    public static IServiceCollection AddQuroMcp(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<McpOptions>().Bind(configuration.GetSection(McpOptions.SectionName));
        services.AddSingleton<McpRowLimit>();
        services.AddScoped<IQuroRestClient, QuroRestClient>();
        services.AddHttpClient(McpOptions.RestClientName, (provider, client) =>
        {
            var baseUrl = provider.GetRequiredService<IOptions<McpOptions>>().Value.RestBaseUrl;
            if (!string.IsNullOrWhiteSpace(baseUrl))
            {
                client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
            }
            client.Timeout = RestTimeout;
        });

        services.AddRateLimiter(o => o.AddPolicy<string, McpRateLimiterPolicy>(McpRateLimiterPolicy.Name));

        // Enterprise modules add their own tool classes the same way (mcp-server.md 7장). The tool collection always exists,
        // so the tools capability and tools/list answer even while no tool is registered yet
        services.AddMcpServer(o => o.ToolCollection ??= [])
            .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
            .WithToolsFromAssembly(typeof(McpSetup).Assembly)
            // Tool and argument descriptions in the request language (mcp-server.md 3장)
            .WithRequestFilters(f => f
                .AddListToolsFilter(McpToolDescriptions.Filter)
                // One log event and one sys_mcp_call_log row per tool call, for every tool (mcp-server.md 5장, BC-BR-697)
                .AddCallToolFilter(McpCallLogFilter.Filter));
        return services;
    }

    /// <summary>
    /// Maps /mcp unless <c>Mcp:Enabled</c> is false (then 404). The default policy is the REST one: signed in (JWT or X-Api-Key)
    /// and no pending password change; without valid authentication 401 AUTH-006 comes before any MCP work.
    /// </summary>
    public static IEndpointRouteBuilder MapQuroMcp(this IEndpointRouteBuilder endpoints)
    {
        if (!endpoints.ServiceProvider.GetRequiredService<IOptions<McpOptions>>().Value.Enabled)
        {
            return endpoints;
        }
        endpoints.MapMcp(McpOptions.Path)
            .RequireAuthorization()
            .RequireRateLimiting(McpRateLimiterPolicy.Name);
        return endpoints;
    }

    /// <summary>True for a request on the MCP endpoint (client_type AI, BC-BR-694).</summary>
    public static bool IsMcpRequest(HttpContext context) =>
        context.Request.Path.StartsWithSegments(McpOptions.Path, StringComparison.OrdinalIgnoreCase);
}
