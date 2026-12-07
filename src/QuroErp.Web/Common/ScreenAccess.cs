using Microsoft.AspNetCore.Components.Authorization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;

namespace QuroErp.Web.Common;

/// <summary>
/// Write access of a screen: whether its new, save, delete and action buttons are enabled (security.md "화면 쓰기 권한").
/// Screens ask this service and never check roles themselves.
/// </summary>
public interface IScreenAccess
{
    /// <summary>The signed-in user can write on the screen with this path, e.g. <c>/bc/item</c>.</summary>
    Task<bool> CanWriteAsync(string screenPath);

    /// <summary>
    /// The signed-in user is a system admin (BC-BR-322): only they change what every company shares, such as the security settings
    /// and whether a company is in use.
    /// </summary>
    Task<bool> IsSystemAdminAsync();
}

/// <summary>Screen access API client (GET api/auth/screen-access).</summary>
public sealed class ScreenAccessApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <exception cref="ApiProblemException">The API failed, or the session has no token (401).</exception>
    public async Task<ScreenAccessResponse> GetAsync(string screenPath, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, AuthRoutes.ScreenAccessOf(screenPath)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<ScreenAccessResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Screen access API returned an empty body.");
    }
}

/// <summary>
/// BC-BR-214, the same rule as the API: a screen is writable when a menu of its path assigned to the user's role has Full Access.
/// The admin role has no exception. The API answers once per screen path; the answer is kept for this circuit (the session), so a
/// changed assignment shows on the screens after the next sign-in, while the API applies it from the next request (BC-BR-215).
/// When the API cannot answer, the buttons stay disabled and the answer is asked again next time.
/// </summary>
public sealed class ScreenAccess(ScreenAccessApiClient api, AuthenticationStateProvider authentication) : IScreenAccess
{
    private readonly Dictionary<string, Task<ScreenAccessResponse>> _paths = new(StringComparer.OrdinalIgnoreCase);

    public async Task<bool> CanWriteAsync(string screenPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(screenPath);
        var path = screenPath.Trim();
        if (!_paths.TryGetValue(path, out var read))
        {
            read = api.GetAsync(path, CancellationToken.None);
            _paths[path] = read;
        }
        try
        {
            return (await read).CanWrite;
        }
        catch (Exception e) when (e is ApiProblemException or HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _paths.Remove(path);
            return false;
        }
    }

    public async Task<bool> IsSystemAdminAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User.HasClaim(WebAuthClaims.SystemAdmin, "true");
}
