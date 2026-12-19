namespace QuroErp.Api.Mcp;

/// <summary>MCP endpoint settings, section <c>Mcp</c> (mcp-server.md 6장).</summary>
public sealed class McpOptions
{
    public const string SectionName = "Mcp";

    /// <summary>The one MCP endpoint path (mcp-server.md 2장). The company comes from authentication, not the path.</summary>
    public const string Path = "/mcp";

    /// <summary>Name of the HttpClient the tools call the REST API with.</summary>
    public const string RestClientName = "QuroRest";

    /// <summary>Error code of a request over the per-minute limit (BC-BR-696).</summary>
    public const string TooManyRequestsCode = "BC-E-691";

    /// <summary>Error code of a REST failure the tool cannot explain: 5xx or time-out (mcp-server.md 3장 "오류").</summary>
    public const string ServerErrorCode = "Common-E-001";

    /// <summary>False: /mcp is not mapped and answers 404.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Base address of the REST API the tools call. Empty: the Api's own address (see <see cref="QuroRestClient"/>).</summary>
    public string? RestBaseUrl { get; set; }

    /// <summary>Rows a list tool returns when no <c>limit</c> is given (BC-BR-695).</summary>
    public int DefaultLimit { get; set; } = 50;

    /// <summary>Most rows a list tool returns; a larger <c>limit</c> counts as this (BC-BR-695).</summary>
    public int MaxLimit { get; set; } = 200;

    /// <summary>MCP requests per minute per user, or per API key (BC-BR-696).</summary>
    public int PermitPerMinute { get; set; } = 60;
}
