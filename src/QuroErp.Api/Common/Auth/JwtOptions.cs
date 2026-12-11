namespace QuroErp.Api.Common.Auth;

/// <summary>내부 토큰(JWT, HS256) 설정. 설정 절 "Jwt". SigningKey는 user-secrets·환경변수로만 둔다.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>HS256 키의 최소 길이 (바이트).</summary>
    public const int MinimumKeyBytes = 32;

    public string Issuer { get; set; } = "QuroErp.Api";

    public string Audience { get; set; } = "QuroErp.Web";

    public string SigningKey { get; set; } = "";

    /// <summary>Default token lifetime (security.md "인증 경로", TASK-CORE-016).</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Token lifetime. Default 30 minutes; the Web refreshes it while its session lives, so a revoked token
    /// (token version changed, BC-BR-130) stops working within this time.
    /// </summary>
    public TimeSpan Lifetime { get; set; } = DefaultLifetime;
}
