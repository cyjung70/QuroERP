using System.Data;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Common.Auth;

/// <summary>The company a login names by its code (bc_company, login.md "로그인 처리" 3).</summary>
public sealed record LoginCompany(long Id, string CompanyCode, string Name);

public interface IAppUserRepository
{
    /// <summary>The company with this code (already trimmed and upper case), or null.</summary>
    Task<LoginCompany?> FindCompanyByCodeAsync(string companyCode, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<AppUser?> FindByUserIdAsync(string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<AppUser?> FindByIdAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Finds and locks the user row so concurrent failures count correctly.</summary>
    Task<AppUser?> LockByUserIdAsync(string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Finds and locks the user row.</summary>
    Task<AppUser?> LockByIdAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Saves failed_count, locked_until, last_login_at and last_login_ip. updated_at and updated_by stay as they are.</summary>
    /// <param name="langCode">New lang_code (the language chosen on the login screen), or null to keep it.</param>
    Task SaveLoginStateAsync(AppUser user, string? langCode, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a new password hash: password_changed_at = now, must_change_password = false, password_valid_dt = NULL
    /// and token_version + 1 (BC-BR-058).
    /// </summary>
    /// <param name="auditUser">User ID written to updated_by.</param>
    Task ChangePasswordAsync(
        long id, string passwordHash, DateTimeOffset now, string auditUser, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Menus of the user's role that are in use, with their parent menu groups (assigned or not), in menu code order.
    /// A menu under a parent that is not in use is left out (app-shell.md 5). Only the company's menus (TASK-CORE-093).
    /// </summary>
    Task<IReadOnlyList<AuthMenu>> FindMenusAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The user's default warehouse, or the company default warehouse when the user has none.</summary>
    Task<AuthWarehouse?> FindDefaultWarehouseAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
