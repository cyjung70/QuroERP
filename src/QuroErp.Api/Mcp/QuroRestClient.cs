using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mcp;

/// <summary>
/// <see cref="IQuroRestClient"/> over the named HttpClient <see cref="McpOptions.RestClientName"/>. Forwards the MCP request's
/// <c>Authorization</c>, <c>X-Api-Key</c> and <c>Accept-Language</c> headers and adds <c>X-Client-Type: AI</c> (BC-BR-694).
/// Header values are never logged.
/// </summary>
public sealed class QuroRestClient(
    IHttpClientFactory httpClientFactory,
    IHttpContextAccessor httpContextAccessor,
    IServer server,
    IStringLocalizer<ApiResource> localizer) : IQuroRestClient
{
    private static readonly string[] ForwardedHeaders = ["Authorization", AuthRoutes.ApiKeyHeader, "Accept-Language"];

    public async Task<RestResult<T>> GetAsync<T>(string pathAndQuery, CancellationToken cancellationToken)
    {
        // Relative only: the caller's credentials must never leave for another host
        if (!pathAndQuery.StartsWith('/') || pathAndQuery.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ArgumentException("A relative path starting with '/' is required.", nameof(pathAndQuery));
        }

        var client = httpClientFactory.CreateClient(McpOptions.RestClientName);
        var baseAddress = client.BaseAddress ?? OwnAddress();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseAddress, pathAndQuery));
        var incoming = httpContextAccessor.HttpContext?.Request.Headers;
        foreach (var name in ForwardedHeaders)
        {
            if (incoming is not null && incoming.TryGetValue(name, out var value) && value.Count > 0)
            {
                request.Headers.TryAddWithoutValidation(name, value.ToString());
            }
        }
        request.Headers.TryAddWithoutValidation(AuthRoutes.ClientTypeHeader, ClientTypes.Ai);

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            return await MapAsync<T>(response, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient time-out
            return Failure<T>(McpOptions.ServerErrorCode);
        }
        catch (HttpRequestException)
        {
            return Failure<T>(McpOptions.ServerErrorCode);
        }
    }

    /// <summary>The REST answer as a tool result (mcp-server.md 3장 "오류").</summary>
    private async Task<RestResult<T>> MapAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return new RestResult<T> { Value = await JsonSerializer.DeserializeAsync<T>(stream, JsonSerializerOptions.Web, cancellationToken) };
        }

        switch (response.StatusCode)
        {
            case HttpStatusCode.NotFound:
                return new RestResult<T> { IsNotFound = true };
            case HttpStatusCode.Unauthorized:
                return Failure<T>(AuthCodes.SessionExpired);
            case HttpStatusCode.Forbidden:
                // No data and no detail of what was refused: only the code and the localized "no permission" message
                return Failure<T>(ProblemCodes.Forbidden);
        }
        if ((int)response.StatusCode >= 500)
        {
            return Failure<T>(McpOptions.ServerErrorCode);
        }

        // 400 and other 4xx (409, 422): the ProblemDetails code and errors[] as they are
        var problem = await ReadProblemAsync(response, cancellationToken);
        if (problem is not { } body || !body.TryGetProperty("code", out var codeElement) || codeElement.ValueKind != JsonValueKind.String)
        {
            return Failure<T>(McpOptions.ServerErrorCode);
        }
        var code = codeElement.GetString()!;
        var message = Text(body, "detail") ?? Text(body, "title") ?? localizer[code].Value;
        JsonElement? errors = body.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Array ? list.Clone() : null;
        return new RestResult<T> { Error = new McpToolError(code, message, errors) };
    }

    private RestResult<T> Failure<T>(string code) => new() { Error = new McpToolError(code, localizer[code].Value) };

    private static async Task<JsonElement?> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement body, string name) =>
        body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    /// <summary>
    /// <c>Mcp:RestBaseUrl</c> not set: the Api's own listening address (http first, a wildcard host as localhost),
    /// otherwise the scheme and host of the MCP request.
    /// </summary>
    private Uri OwnAddress()
    {
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        var address = addresses.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? addresses.FirstOrDefault();
        if (address is not null)
        {
            var builder = new UriBuilder(address.Replace("://+", "://localhost", StringComparison.Ordinal)
                .Replace("://*", "://localhost", StringComparison.Ordinal)
                .Replace("://[::]", "://localhost", StringComparison.Ordinal)
                .Replace("://0.0.0.0", "://localhost", StringComparison.Ordinal));
            return builder.Uri;
        }
        var request = httpContextAccessor.HttpContext?.Request
            ?? throw new InvalidOperationException($"{McpOptions.SectionName}:RestBaseUrl is not set and there is no request address.");
        return new Uri($"{request.Scheme}://{request.Host}");
    }
}
