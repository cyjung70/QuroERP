using System.Data;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Common.Auth;

/// <summary>Login, auto login, logout, current user, token refresh and password change (BC-UC-001, BC-UC-002, login.md, security.md).</summary>
/// <remarks>
/// Failures throw <see cref="AuthException"/> after the failure log and the counters are committed.
/// Raw passwords and tokens are never logged or stored.
/// </remarks>
public sealed class LoginService(
    IAppUserRepository users,
    IUserLoginLogRepository loginLogs,
    IAuthSettingRepository settings,
    IAutoLoginTokenRepository autoLoginTokens,
    IPasswordHistoryRepository passwordHistory,
    IPasswordHashService passwords,
    IAccessTokenIssuer tokens,
    IUnitOfWorkFactory unitOfWork,
    TimeProvider clock,
    IBusinessClock businessClock,
    IEditionInfo edition,
    ILicenseStateProvider license,
    IEnumerable<IMenuFilter> menuFilters)
{
    private readonly IReadOnlyList<IMenuFilter> _menuFilters = menuFilters.ToList();

    private static readonly string[] Languages = ["ko", "en"];

    /// <summary>
    /// Checks the ID and password in the order of login.md "로그인 처리": account → lock → password → status.
    /// </summary>
    /// <param name="origin">IP and User-Agent of the request. Its client type is replaced by <see cref="LoginRequest.ClientType"/> (BC-BR-018).</param>
    public async Task<LoginResponse> LoginAsync(LoginRequest request, AuthClient origin, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.CompanyCode))
        {
            throw new AuthException(AuthCodes.Required, AuthFields.CompanyCode);
        }
        if (string.IsNullOrWhiteSpace(request.LoginId))
        {
            throw new AuthException(AuthCodes.Required, AuthFields.LoginId);
        }
        if (string.IsNullOrEmpty(request.Password))
        {
            throw new AuthException(AuthCodes.Required, AuthFields.Password);
        }

        // The request's own edition or license state is never read: the server decides them (BC-BR-018)
        var usage = Usage(ClientTypes.Resolve(request.ClientType));
        var client = origin with { ClientType = usage.ClientType };
        var companyCode = AppUser.NormalizeCompanyCode(request.CompanyCode);
        var userId = AppUser.NormalizeUserId(request.LoginId);
        var password = request.Password;
        var now = clock.GetUtcNow();
        var today = Today();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var setting = await GetSettingAsync(tx, cancellationToken);
        // The company first, then its user (BC-BR-017). An unknown company is the same AUTH-002 as an unknown ID (login.md step 4)
        var company = companyCode.Length <= AppUser.MaxCompanyCodeLength
            ? await users.FindCompanyByCodeAsync(companyCode, tx, cancellationToken)
            : null;
        var user = company is not null && userId.Length <= AppUser.MaxUserIdLength
            ? await users.LockByUserIdAsync(userId, company.Id, tx, cancellationToken)
            : null;

        AuthException? failure = null;
        var eventType = LoginEvents.LoginFail;
        if (user is null)
        {
            // Hash anyway so the response time does not tell whether the ID exists. Unknown IDs never lock
            passwords.Hash(password);
            failure = new AuthException(AuthCodes.InvalidCredentials);
        }
        else
        {
            user.ReleaseExpiredLock(now);
            if (user.IsLocked(now))
            {
                // Attempts during a lock neither count nor extend it
                failure = LockedFailure(user);
            }
            else if (password.Length > AppUser.MaxPasswordLength || !passwords.Verify(user.PasswordHash, password))
            {
                if (user.RecordFailure(now, setting))
                {
                    eventType = LoginEvents.Locked;
                    failure = LockedFailure(user);
                }
                else
                {
                    failure = new AuthException(AuthCodes.InvalidCredentials)
                    {
                        RemainingAttempts = setting.ShowRemainingAttempts ? user.RemainingAttempts(setting) : null,
                    };
                }
            }
            else if (!user.CanLogin(today))
            {
                // Status is checked only after a correct password
                failure = new AuthException(AuthCodes.Inactive);
            }
        }

        if (failure is not null)
        {
            if (user is not null)
            {
                await users.SaveLoginStateAsync(user, null, tx, cancellationToken);
            }
            // Without a company the attempt has no history; the request rate limit stops guessing (login.md step 4)
            if (company is not null)
            {
                await loginLogs.InsertAsync(
                    Log(now, user?.Id, request.LoginId, client, false, eventType, failure.Code, usage),
                    company.Id, tx, cancellationToken);
            }
            await uow.CommitAsync(cancellationToken);
            throw failure;
        }

        var previousAt = user!.LastLoginAt;
        var previousIp = user.LastLoginIp;
        var language = Language(request.Language);
        user.RecordSuccess(now, client.IpAddr);
        await users.SaveLoginStateAsync(user, language, tx, cancellationToken);

        (string Token, DateTimeOffset ExpiresAt)? autoLogin = null;
        if (request.AutoLogin && setting.AutoLoginEnabled)
        {
            autoLogin = await IssueAutoLoginTokenAsync(user, setting, client, now, tx, cancellationToken);
        }

        await loginLogs.InsertAsync(
            Log(now, user.Id, request.LoginId, client, true, LoginEvents.LoginOk, null, usage),
            company!.Id, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return ToResponse(user, language ?? user.LangCode, setting, now, today, previousAt, previousIp, autoLogin, usage);
    }

    /// <summary>
    /// Signs in with an auto-login token and replaces it with a new one (login.md "자동 로그인").
    /// A revoked token coming back is treated as stolen: every token of that user is revoked.
    /// </summary>
    public async Task<LoginResponse> AutoLoginAsync(AutoLoginRequest request, AuthClient client, CancellationToken cancellationToken)
    {
        var usage = Usage(client.ClientType);
        var now = clock.GetUtcNow();
        var today = Today();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var setting = await GetSettingAsync(tx, cancellationToken);
        if (!setting.AutoLoginEnabled || string.IsNullOrEmpty(request.Token))
        {
            throw new AuthException(AuthCodes.AutoLoginExpired);
        }

        var tokenHash = AutoLoginToken.Hash(request.Token);
        var found = await autoLoginTokens.FindByHashAsync(tokenHash, false, tx, cancellationToken);
        if (found is null)
        {
            throw new AuthException(AuthCodes.AutoLoginExpired);
        }

        // Lock order user → tokens, the same as login and revoke-all. The token's company is its user's company
        var companyId = found.CompanyId;
        var user = await users.LockByIdAsync(found.AppUserId, companyId, tx, cancellationToken);
        var token = await autoLoginTokens.FindByHashAsync(tokenHash, true, tx, cancellationToken);
        if (user is null || token is null)
        {
            throw new AuthException(AuthCodes.AutoLoginExpired);
        }
        // A company not in use is the same AUTH-002 as an unknown company code (BC-BR-323). The token stays, so it works again once
        // the company is activated
        if (!user.CompanyActive)
        {
            throw new AuthException(AuthCodes.InvalidCredentials);
        }

        user.ReleaseExpiredLock(now);
        var valid = false;
        if (token.RevokedAt is not null)
        {
            await autoLoginTokens.RevokeAllAsync(user.Id, now, companyId, tx, cancellationToken);
        }
        else if (token.ExpiresAt <= now
            || user.PasswordChangedAt > token.CreatedAt
            || user.IsLocked(now)
            || !user.CanLogin(today))
        {
            await autoLoginTokens.RevokeAsync(user.Id, tokenHash, now, companyId, tx, cancellationToken);
        }
        else
        {
            valid = true;
        }

        if (!valid)
        {
            await users.SaveLoginStateAsync(user, null, tx, cancellationToken);
            await loginLogs.InsertAsync(
                Log(now, user.Id, user.UserId, client, false, LoginEvents.AutoLogin, AuthCodes.AutoLoginExpired, usage),
                companyId, tx, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            throw new AuthException(AuthCodes.AutoLoginExpired);
        }

        var previousAt = user.LastLoginAt;
        var previousIp = user.LastLoginIp;
        await autoLoginTokens.RevokeAsync(user.Id, tokenHash, now, companyId, tx, cancellationToken);
        var rotated = await IssueAutoLoginTokenAsync(user, setting, client, now, tx, cancellationToken);
        user.RecordSuccess(now, client.IpAddr);
        await users.SaveLoginStateAsync(user, null, tx, cancellationToken);
        await loginLogs.InsertAsync(
            Log(now, user.Id, user.UserId, client, true, LoginEvents.AutoLogin, null, usage),
            companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return ToResponse(user, user.LangCode, setting, now, today, previousAt, previousIp, rotated, usage);
    }

    /// <summary>
    /// Revokes this device's auto-login token, if any, and logs LOGOUT. The saved user ID stays.
    /// Without a session (<paramref name="appUserId"/> null) only the given live token is revoked and logged for its user;
    /// an unknown or revoked token does nothing and is not a theft signal (login.md "로그아웃").
    /// </summary>
    /// <param name="companyId">The session's company; with no session the token's company is used.</param>
    public async Task LogoutAsync(long? appUserId, long? companyId, LogoutRequest request, AuthClient client, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var tokenHash = string.IsNullOrEmpty(request.AutoLoginToken) ? null : AutoLoginToken.Hash(request.AutoLoginToken);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        if (appUserId is null || companyId is null)
        {
            var found = tokenHash is null ? null : await autoLoginTokens.FindByHashAsync(tokenHash, false, tx, cancellationToken);
            if (found is null || found.RevokedAt is not null)
            {
                return;
            }
            appUserId = found.AppUserId;
            companyId = found.CompanyId;
        }
        var user = await users.FindByIdAsync(appUserId.Value, companyId.Value, tx, cancellationToken);
        if (user is null)
        {
            return;
        }
        if (tokenHash is not null)
        {
            await autoLoginTokens.RevokeAsync(user.Id, tokenHash, now, companyId.Value, tx, cancellationToken);
        }
        await loginLogs.InsertAsync(
            Log(now, user.Id, user.UserId, client, true, LoginEvents.Logout, null, Usage(client.ClientType)),
            companyId.Value, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>The settings the login screen shows before sign-in (BC-UC-001 screen items 7 and 10).</summary>
    public async Task<LoginOptionsResponse> GetLoginOptionsAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var setting = await GetSettingAsync(uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new LoginOptionsResponse(setting.AutoLoginEnabled, setting.PasswordResetMode, setting.SessionIdleMinutes);
    }

    /// <summary>
    /// User, permissions (role menus), default warehouse and company name. AUTH-006 if the user can no longer sign in.
    /// The menus filtered by role and country then go through the registered menu filters with the license state now (BC-BR-020).
    /// </summary>
    /// <param name="companyId">The session's company (token claim).</param>
    public async Task<MeResponse> MeAsync(long appUserId, long companyId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var today = Today();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var user = await users.FindByIdAsync(appUserId, companyId, tx, cancellationToken);
        if (user is null || !user.CompanyActive || !user.CanLogin(today) || user.IsLocked(now))
        {
            throw new AuthException(AuthCodes.SessionExpired);
        }
        var setting = await GetSettingAsync(tx, cancellationToken);
        var menus = await users.FindMenusAsync(user.Id, companyId, tx, cancellationToken);
        var warehouse = await users.FindDefaultWarehouseAsync(user.Id, companyId, tx, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        var filtered = await MenuFilters.ApplyAsync(menus, _menuFilters,
            new MenuFilterContext(user.Id, companyId, user.RoleCode, edition.Edition, license.LicenseState), cancellationToken);

        return new MeResponse(
            user.UserId, user.UserName, user.RoleCode, user.LangCode, user.RequiresPasswordChange(now, today, setting),
            user.LastLoginAt, user.LastLoginIp, warehouse, filtered, user.CompanyName);
    }

    /// <summary>
    /// 로그인한 사용자의 토큰을 다시 발급한다. 그 사이 사용 중지·잠금된 사용자면 null.
    /// Also null when the token's version is older than the user's (password changed or tokens revoked, BC-BR-130).
    /// </summary>
    /// <param name="tokenVersion">Token version carried by the token being refreshed.</param>
    /// <param name="companyId">
    /// Company carried by the token being refreshed. The new token keeps it; null when it is not the user's company (security.md "회사 격리").
    /// </param>
    /// <param name="clientType">The request's client type (BC-BR-018). Edition and license state are read again now.</param>
    public async Task<LoginResponse?> RefreshAsync(
        long appUserId, int tokenVersion, long companyId, string clientType, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var today = Today();

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var user = await users.FindByIdAsync(appUserId, companyId, uow.Transaction, cancellationToken);
        var setting = await GetSettingAsync(uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return user is not null && user.TokenVersion == tokenVersion && user.CompanyId == companyId && user.CompanyActive
            && user.CanLogin(today) && !user.IsLocked(now)
            ? ToResponse(user, user.LangCode, setting, now, today, user.LastLoginAt, user.LastLoginIp, null, Usage(clientType))
            : null;
    }

    /// <summary>
    /// Changes the signed-in user's password (BC-BR-051~059) and returns a new token for the current session.
    /// In one transaction: a history row with the old hash, the new hash, token version + 1 and every auto-login token
    /// revoked (BC-BR-058). Other sessions stop at their next refresh.
    /// </summary>
    /// <remarks>[추정] A wrong current password does not count toward the login lock; the auth rate limit applies.</remarks>
    /// <param name="companyId">The session's company (token claim).</param>
    /// <param name="clientType">The request's client type for the new token (BC-BR-018).</param>
    public async Task<LoginResponse> ChangePasswordAsync(
        long appUserId, long companyId, ChangePasswordRequest request, string clientType, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.CurrentPassword))
        {
            throw new AuthException(AuthCodes.Required, AuthFields.CurrentPassword);
        }
        if (string.IsNullOrEmpty(request.NewPassword))
        {
            throw new AuthException(AuthCodes.Required, AuthFields.NewPassword);
        }

        var now = clock.GetUtcNow();
        var today = Today();
        var newPassword = request.NewPassword;

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        var user = await users.LockByIdAsync(appUserId, companyId, tx, cancellationToken);
        if (user is null || !user.CompanyActive || !user.CanLogin(today) || user.IsLocked(now))
        {
            throw new AuthException(AuthCodes.SessionExpired);
        }
        // BC-BR-059: the current password is checked first
        if (request.CurrentPassword.Length > AppUser.MaxPasswordLength || !passwords.Verify(user.PasswordHash, request.CurrentPassword))
        {
            throw new AuthException(AuthCodes.CurrentPasswordIncorrect);
        }

        var setting = await GetSettingAsync(tx, cancellationToken);
        // BC-BR-055: the history count includes the current password
        var recent = setting.PasswordHistoryCount > 1
            ? await passwordHistory.FindRecentAsync(user.Id, setting.PasswordHistoryCount - 1, companyId, tx, cancellationToken)
            : [];
        var violation = PasswordPolicy.FirstViolation(newPassword, user.UserId, setting, () =>
            setting.PasswordHistoryCount > 0
            && (passwords.Verify(user.PasswordHash, newPassword) || recent.Any(hash => passwords.Verify(hash, newPassword))));
        if (violation is not null)
        {
            throw new AuthException(violation.Code, violation.Args);
        }

        await passwordHistory.InsertAsync(user.Id, user.PasswordHash, user.UserId, companyId, tx, cancellationToken);
        await users.ChangePasswordAsync(user.Id, passwords.Hash(newPassword), now, user.UserId, companyId, tx, cancellationToken);
        await autoLoginTokens.RevokeAllAsync(user.Id, now, companyId, tx, cancellationToken);
        var changed = await users.FindByIdAsync(user.Id, companyId, tx, cancellationToken)
            ?? throw new InvalidOperationException("The user disappeared while changing the password.");
        await uow.CommitAsync(cancellationToken);

        return ToResponse(changed, changed.LangCode, setting, now, today, changed.LastLoginAt, changed.LastLoginIp, null, Usage(clientType));
    }

    // [추정] 업무 날짜는 서버 현지 날짜로 본다
    // Sign-in validity and password expiry dates are business dates in the company time zone (BC-BR-318)
    private DateOnly Today() => businessClock.Today();

    private async Task<AuthSetting> GetSettingAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        await settings.GetAsync(transaction, cancellationToken) ?? new AuthSetting();

    private static string? Language(string? language) =>
        language is not null && Languages.Contains(language, StringComparer.OrdinalIgnoreCase) ? language.ToLowerInvariant() : null;

    private static AuthException LockedFailure(AppUser user) =>
        new(AuthCodes.Locked) { LockedUntil = user.LockedUntil };

    private async Task<(string Token, DateTimeOffset ExpiresAt)> IssueAutoLoginTokenAsync(
        AppUser user, AuthSetting setting, AuthClient client, DateTimeOffset now,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var token = AutoLoginToken.Create();
        var expiresAt = now.AddDays(setting.AutoLoginValidDays);
        await autoLoginTokens.InsertAsync(
            user.Id, AutoLoginToken.Hash(token), expiresAt, client.UserAgent, now,
            user.CompanyId ?? throw new InvalidOperationException("A user without a company cannot sign in."), transaction, cancellationToken);
        return (token, expiresAt);
    }

    private LoginResponse ToResponse(
        AppUser user, string? language, AuthSetting setting, DateTimeOffset now, DateOnly today,
        DateTimeOffset? lastLoginAt, string? lastLoginIp, (string Token, DateTimeOffset ExpiresAt)? autoLogin, UsageCodes usage)
    {
        var mustChangePassword = user.RequiresPasswordChange(now, today, setting);
        var token = tokens.Issue(user, mustChangePassword, usage, now);
        return new LoginResponse(
            token.Token, token.ExpiresAt, user.UserId, user.UserName, user.RoleCode, mustChangePassword, language,
            lastLoginAt, lastLoginIp, autoLogin?.Token, autoLogin?.ExpiresAt, user.CompanyCode, user.CompanyName, user.IsSystemAdmin,
            usage.Edition, usage.LicenseState);
    }

    // The server's edition and license state at this moment (BC-BR-018): a later change shows from the next sign-in or refresh
    private UsageCodes Usage(string clientType) => UsageCodes.Of(edition, license, clientType);

    private static UserLoginLog Log(
        DateTimeOffset now, long? appUserId, string loginUserId, AuthClient client, bool success, string eventType, string? resultCode,
        UsageCodes usage) =>
        new(now, appUserId, loginUserId, client.IpAddr, success, eventType, resultCode, client.UserAgent,
            usage.Edition, usage.LicenseState, usage.ClientType);
}
