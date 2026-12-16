using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace QuroErp.Web.Auth;

/// <summary>
/// 현재 로그인 세션의 내부 토큰을 돌려준다. API 클라이언트가 Authorization: Bearer로 붙인다.
/// From 10 minutes before the token expires it is refreshed while the session lives (TASK-CORE-016, <see cref="AccessTokenRefresher"/>).
/// When the Api refuses the refresh (token version changed, BC-BR-130) the session is cleared and the screen goes to the login page.
/// </summary>
public sealed class AccessTokenProvider(
    AuthenticationStateProvider authenticationState, AccessTokenStore store, AuthApiClient authApi, TimeProvider clock,
    NavigationManager navigation, WebLoginPath? loginPath = null)
{
    // The host registers the setting (AddWebAuthentication); without it, Community's login screen
    private readonly WebLoginPath _loginPath = loginPath ?? new WebLoginPath(null);

    private readonly AccessTokenRefresher _refresher = new(store, authApi, clock);

    /// <summary>The token is refreshed when it expires within this time.</summary>
    public static TimeSpan RefreshBefore => AccessTokenRefresher.RefreshBefore;

    /// <returns>로그인하지 않았거나 세션이 끝났으면 null.</returns>
    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        var state = await authenticationState.GetAuthenticationStateAsync();
        var sessionId = state.User.FindFirst(WebAuthClaims.SessionId)?.Value;
        if (sessionId is null || store.Get(sessionId) is null)
        {
            return null;
        }
        // An Api call from an interactive screen is a request of the user too (login.md "세션": 요청마다 연장)
        store.Touch(sessionId);

        var token = await _refresher.GetAsync(sessionId, cancellationToken);
        if (token.Refused)
        {
            GoToLogin();
        }
        return token.Login?.AccessToken;
    }

    /// <summary>
    /// bc_company.id of the signed-in company, from the session's token; null when not signed in. Does not count as activity.
    /// For caches the screens of a circuit share (TASK-CORE-091).
    /// </summary>
    public async Task<long?> GetCompanyIdAsync()
    {
        var state = await authenticationState.GetAuthenticationStateAsync();
        var sessionId = state.User.FindFirst(WebAuthClaims.SessionId)?.Value;
        return sessionId is not null && store.Get(sessionId) is { } login ? AccessTokenClaims.CompanyId(login.AccessToken) : null;
    }

    // A full page load: the cookie of the removed session is rejected and signed out, then the login page shows (BC-BR-130)
    private void GoToLogin()
    {
        string returnUrl;
        try
        {
            returnUrl = "/" + navigation.ToBaseRelativePath(navigation.Uri);
        }
        catch (InvalidOperationException)
        {
            // Not inside a Blazor render (no page address): the next page request goes to the login page instead
            return;
        }
        navigation.NavigateTo(_loginPath.WithReturnUrl(returnUrl), forceLoad: true);
    }
}
