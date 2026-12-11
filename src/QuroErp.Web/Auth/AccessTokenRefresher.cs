using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Web.Auth;

/// <summary>
/// Keeps a live session's internal token fresh (security.md "인증 경로", TASK-CORE-016): from <see cref="RefreshBefore"/>
/// before it expires the token is replaced through POST /api/auth/refresh. An ended session is never refreshed.
/// </summary>
public sealed class AccessTokenRefresher(AccessTokenStore store, AuthApiClient authApi, TimeProvider clock)
{
    /// <summary>The token is refreshed when it expires within this time (10 minutes of the default 30).</summary>
    public static readonly TimeSpan RefreshBefore = TimeSpan.FromMinutes(10);

    /// <summary>True when the token should be refreshed at <paramref name="now"/>.</summary>
    public static bool IsDue(LoginResponse login, DateTimeOffset now) => login.ExpiresAt - now <= RefreshBefore;

    /// <summary>
    /// The session's token, refreshed first when due. Does not count as activity.
    /// When the Api refuses the refresh (401: token version changed, user not in use, BC-BR-130) the session is removed.
    /// </summary>
    public async Task<SessionToken> GetAsync(string sessionId, CancellationToken cancellationToken)
    {
        if (store.Get(sessionId) is not { } login)
        {
            return SessionToken.Ended;
        }
        if (!IsDue(login, clock.GetUtcNow()))
        {
            return new SessionToken(login, Refused: false);
        }

        var refreshed = await authApi.RefreshAsync(login.AccessToken, cancellationToken);
        if (refreshed is null)
        {
            store.Remove(sessionId);
            return new SessionToken(null, Refused: true);
        }
        store.Replace(sessionId, refreshed);
        return new SessionToken(refreshed, Refused: false);
    }
}

/// <summary>A session's current token.</summary>
/// <param name="Login">The login with the current token; null when the session ended.</param>
/// <param name="Refused">True when the session ended now because the Api refused the refresh.</param>
public readonly record struct SessionToken(LoginResponse? Login, bool Refused)
{
    public static SessionToken Ended => new(null, Refused: false);
}
