using System.Data;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Tests.Common.Auth;

internal sealed class FakeUnitOfWorkFactory : IUnitOfWorkFactory
{
    public int Commits { get; private set; }

    public Task<IUnitOfWork> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<IUnitOfWork>(new FakeUnitOfWork(this));

    private sealed class FakeUnitOfWork(FakeUnitOfWorkFactory owner) : IUnitOfWork
    {
        public IDbTransaction Transaction => null!;

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            owner.Commits++;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

internal sealed class FakeAppUserRepository : IAppUserRepository
{
    public List<AppUser> Users { get; } = [];

    /// <summary>User IDs locked with FOR UPDATE, in order.</summary>
    public List<string> Locked { get; } = [];

    /// <summary>Saved login states: (user id, failed count, locked until, lang code).</summary>
    public List<(long Id, int FailedCount, DateTimeOffset? LockedUntil, string? LangCode)> Saved { get; } = [];

    public List<AuthMenu> Menus { get; } = [];

    public AuthWarehouse? DefaultWarehouse { get; set; }

    /// <summary>Companies by code; company 1 is MAIN (TASK-CORE-092).</summary>
    public List<LoginCompany> Companies { get; } = [new(1, "MAIN", "Main company")];

    public Task<LoginCompany?> FindCompanyByCodeAsync(string companyCode, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Companies.SingleOrDefault(c => c.CompanyCode == companyCode));

    // A user is found only inside its company, as in the repository
    public Task<AppUser?> FindByUserIdAsync(string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.UserId == userId && u.CompanyId == companyId));

    public Task<AppUser?> FindByIdAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Users.SingleOrDefault(u => u.Id == id && u.CompanyId == companyId));

    public Task<AppUser?> LockByUserIdAsync(string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Locked.Add(userId);
        return FindByUserIdAsync(userId, companyId, transaction, cancellationToken);
    }

    public Task<AppUser?> LockByIdAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        FindByIdAsync(id, companyId, transaction, cancellationToken);

    public Task SaveLoginStateAsync(AppUser user, string? langCode, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Saved.Add((user.Id, user.FailedCount, user.LockedUntil, langCode));
        return Task.CompletedTask;
    }

    public Task ChangePasswordAsync(
        long id, string passwordHash, DateTimeOffset now, string auditUser, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var index = Users.FindIndex(u => u.Id == id && u.CompanyId == companyId);
        Users[index] = WithNewPassword(Users[index], passwordHash, now);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AuthMenu>> FindMenusAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AuthMenu>>(Menus);

    /// <summary>The user after ChangePasswordAsync: AppUser has init-only properties, so a copy replaces it.</summary>
    internal static AppUser WithNewPassword(AppUser u, string passwordHash, DateTimeOffset now) => new()
    {
        Id = u.Id,
        CompanyId = u.CompanyId,
        CompanyCode = u.CompanyCode,
        CompanyName = u.CompanyName,
        UserId = u.UserId,
        PasswordHash = passwordHash,
        MustChangePassword = false,
        UserName = u.UserName,
        RoleCode = u.RoleCode,
        ValidFlag = u.ValidFlag,
        UserValidDt = u.UserValidDt,
        PasswordValidDt = null,
        LangCode = u.LangCode,
        PasswordChangedAt = now,
        DefaultWarehouseId = u.DefaultWarehouseId,
        TokenVersion = u.TokenVersion + 1,
    };

    public Task<AuthWarehouse?> FindDefaultWarehouseAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(DefaultWarehouse);
}

internal sealed class FakeAuthSettingRepository : IAuthSettingRepository
{
    public AuthSetting Setting { get; set; } = new();

    public DateTimeOffset UpdatedAt { get; set; } = new(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);

    public int Updates { get; private set; }

    public Task<AuthSetting?> GetAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<AuthSetting?>(Setting);

    public Task<AuthSettingRow?> FindForEditAsync(bool forUpdate, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<AuthSettingRow?>(new AuthSettingRow(Setting, UpdatedAt));

    public Task<bool> UpdateAsync(
        AuthSetting setting, DateTimeOffset expectedUpdatedAt, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (expectedUpdatedAt != UpdatedAt)
        {
            return Task.FromResult(false);
        }
        Updates++;
        Setting = setting;
        UpdatedAt = UpdatedAt.AddMinutes(1);
        return Task.FromResult(true);
    }
}

/// <summary>sys_auto_login_token in memory, keyed by hash.</summary>
internal sealed class FakeAutoLoginTokenRepository : IAutoLoginTokenRepository
{
    public Dictionary<string, AutoLoginTokenRow> Tokens { get; } = [];

    public Task<AutoLoginTokenRow?> FindByHashAsync(
        string tokenHash, bool forUpdate, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Tokens.GetValueOrDefault(tokenHash));

    public Task InsertAsync(
        long appUserId, string tokenHash, DateTimeOffset expiresAt, string? userAgent, DateTimeOffset now, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Tokens.Add(tokenHash, new AutoLoginTokenRow(Tokens.Count + 1, appUserId, companyId, expiresAt, null, now));
        return Task.CompletedTask;
    }

    public Task RevokeAsync(
        long appUserId, string tokenHash, DateTimeOffset now, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (Tokens.TryGetValue(tokenHash, out var token) && token.AppUserId == appUserId && token.CompanyId == companyId && token.RevokedAt is null)
        {
            Tokens[tokenHash] = token with { RevokedAt = now };
        }
        return Task.CompletedTask;
    }

    public Task RevokeAllAsync(long appUserId, DateTimeOffset now, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var (hash, token) in Tokens
                     .Where(t => t.Value.AppUserId == appUserId && t.Value.CompanyId == companyId && t.Value.RevokedAt is null).ToList())
        {
            Tokens[hash] = token with { RevokedAt = now };
        }
        return Task.CompletedTask;
    }

    public Task RevokeEveryUserAsync(DateTimeOffset now, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var (hash, token) in Tokens.Where(t => t.Value.RevokedAt is null).ToList())
        {
            Tokens[hash] = token with { RevokedAt = now };
        }
        return Task.CompletedTask;
    }
}

/// <summary>sys_password_history in memory, oldest first.</summary>
internal sealed class FakePasswordHistoryRepository : IPasswordHistoryRepository
{
    public List<(long AppUserId, string PasswordHash, string AuditUser)> Rows { get; } = [];

    /// <summary>The company of each row in <see cref="Rows"/>.</summary>
    public List<long> CompanyIds { get; } = [];

    public Task<IReadOnlyList<string>> FindRecentAsync(
        long appUserId, int count, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(Rows.Where((r, i) => r.AppUserId == appUserId && CompanyIds[i] == companyId)
            .Select(r => r.PasswordHash).Reverse().Take(count).ToList());

    public Task InsertAsync(
        long appUserId, string passwordHash, string auditUser, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Rows.Add((appUserId, passwordHash, auditUser));
        CompanyIds.Add(companyId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeUserLoginLogRepository : IUserLoginLogRepository
{
    public List<UserLoginLog> Logs { get; } = [];

    /// <summary>The company of each log in <see cref="Logs"/>.</summary>
    public List<long> CompanyIds { get; } = [];

    public Task InsertAsync(UserLoginLog log, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Logs.Add(log);
        CompanyIds.Add(companyId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeApiClientRepository : IApiClientRepository
{
    public Dictionary<string, ApiClient> ClientsByKeyHash { get; } = [];

    public Task<ApiClient?> FindByKeyHashAsync(string keyHash, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(ClientsByKeyHash.GetValueOrDefault(keyHash));
}

/// <summary>해시 대신 접두어를 붙인다. 계산 횟수를 센다.</summary>
internal sealed class FakePasswordHashService : IPasswordHashService
{
    public int HashCalls { get; private set; }

    public string Hash(string password)
    {
        HashCalls++;
        return "hash:" + password;
    }

    public bool Verify(string passwordHash, string password) => passwordHash == "hash:" + password;
}

internal sealed class FakeAccessTokenIssuer : IAccessTokenIssuer
{
    /// <summary>The usage codes of each issued token, in order.</summary>
    public List<UsageCodes> Usages { get; } = [];

    public AccessToken Issue(AppUser user, bool mustChangePassword, UsageCodes usage, DateTimeOffset now)
    {
        Usages.Add(usage);
        return new($"token-{user.Id}{(mustChangePassword ? "-pwd" : "")}{(user.TokenVersion > 0 ? $"-v{user.TokenVersion}" : "")}", now.AddHours(24));
    }
}

/// <summary>A higher-edition host's values, to check that a registered implementation is the one used.</summary>
internal sealed class FakeEditionInfo(string edition = Editions.Enterprise) : IEditionInfo
{
    public string Edition => edition;
}

internal sealed class FakeLicenseStateProvider(string licenseState = LicenseStates.Valid) : ILicenseStateProvider
{
    public string LicenseState { get; set; } = licenseState;
}
