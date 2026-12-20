using System.Globalization;
using System.Security.Claims;

namespace QuroErp.Api.Common.Auth;

/// <summary>토큰·API 키 인증이 만드는 클레임 이름.</summary>
public static class AuthClaims
{
    /// <summary>sys_app_user.id (JWT sub).</summary>
    public const string Subject = "sub";

    /// <summary>사용자 ID 또는 API 클라이언트 코드.</summary>
    public const string Name = "name";

    /// <summary>bc_company.id of the signed-in company, or of the API key (security.md "회사 격리").</summary>
    public const string Company = "company";

    /// <summary>sys_role.role_code.</summary>
    public const string Role = "role";

    /// <summary>"true" while the user must change the password. Other APIs then return 403 AUTH-005.</summary>
    public const string MustChangePassword = "pwd_change";

    public const string True = "true";

    /// <summary>sys_app_user.token_version when the token was issued. Refresh fails for an older version (BC-BR-130).</summary>
    public const string TokenVersion = "ver";

    /// <summary>Edition when the token was issued: COMMUNITY or ENTERPRISE (BC-BR-019). Decided by the server; never used for permissions.</summary>
    public const string Edition = "edition";

    /// <summary>License state when the token was issued: NONE, VALID or EXPIRED (BC-BR-019).</summary>
    public const string LicenseState = "license_state";

    /// <summary>Client type of the sign-in or refresh: WEB, API, AI or INTERFACE (BC-BR-018). For reference only.</summary>
    public const string ClientType = "client_type";

    /// <summary>sys_api_client.id of an API key caller. Only the API key authentication adds it; a token never has it.</summary>
    public const string ApiClient = "api_client";

    /// <summary>The API key of the request (sys_api_client.id), null for a user token.</summary>
    public static long? GetApiClientId(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(ApiClient), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>Token version of the request. [추정] A token without the claim (issued before it existed) counts as 0.</summary>
    public static int GetTokenVersion(this ClaimsPrincipal user) =>
        int.TryParse(user.FindFirstValue(TokenVersion), NumberStyles.Integer, CultureInfo.InvariantCulture, out var version) ? version : 0;

    /// <summary>Company of the request. Null when the claim is missing or is not a positive number.</summary>
    public static long? GetCompanyId(this ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(Company), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>sys_app_user.id를 읽는다. JWT로 인증한 요청에서만 쓴다.</summary>
    public static long GetAppUserId(this ClaimsPrincipal user) =>
        long.Parse(user.FindFirstValue(Subject) ?? throw new InvalidOperationException("sub 클레임이 없다."), CultureInfo.InvariantCulture);
}
