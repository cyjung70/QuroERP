using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Common.Auth;

/// <summary>Where an auth request came from. Stored in the login log.</summary>
/// <param name="IpAddr">Browser IP (X-Forwarded-For from Web).</param>
/// <param name="UserAgent">Browser User-Agent, cut to <see cref="MaxUserAgentLength"/>.</param>
/// <param name="ClientType">One of <see cref="ClientTypes"/>, already resolved from the request (BC-BR-018).</param>
public sealed record AuthClient(string? IpAddr, string? UserAgent, string ClientType = ClientTypes.Web)
{
    public const int MaxUserAgentLength = 300;

    /// <param name="clientType">The client type the request sent; an empty or unknown value becomes <see cref="ClientTypes.Web"/>.</param>
    public static AuthClient Create(string? ipAddr, string? userAgent, string? clientType = null) =>
        new(ipAddr, userAgent is { Length: > MaxUserAgentLength } ? userAgent[..MaxUserAgentLength] : userAgent, ClientTypes.Resolve(clientType));
}
