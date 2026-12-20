namespace QuroErp.Contracts.Common.Auth;

/// <summary>인증 API 경로 (login.md, security.md).</summary>
public static class AuthRoutes
{
    public const string Base = "api/auth";
    public const string Login = Base + "/login";
    public const string AutoLogin = Base + "/auto-login";
    public const string Logout = Base + "/logout";
    public const string Me = Base + "/me";
    public const string Refresh = Base + "/refresh";
    public const string ChangePassword = Base + "/change-password";

    /// <summary>GET, anonymous: the settings the login screen needs before sign-in (login.md).</summary>
    public const string LoginOptions = Base + "/login-options";

    /// <summary>GET, any signed-in caller: read and write access of a screen path (BC-BR-214, security.md "화면 쓰기 권한").</summary>
    public const string ScreenAccess = Base + "/screen-access";

    /// <summary>The screen-access URL for a screen path, e.g. <c>/bc/item</c>.</summary>
    public static string ScreenAccessOf(string screenPath) => $"{ScreenAccess}?path={Uri.EscapeDataString(screenPath)}";

    /// <summary>외부 서버가 쓰는 API 키 헤더 (security.md "인증 경로").</summary>
    public const string ApiKeyHeader = "X-Api-Key";

    /// <summary>
    /// Optional client type of a request other than login: WEB, API, AI or INTERFACE (login.md "에디션·클라이언트 구분 코드", BC-BR-018).
    /// </summary>
    public const string ClientTypeHeader = "X-Client-Type";
}
