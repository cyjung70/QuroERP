using System.Data;
using Dapper;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Bc.Menus;
using QuroErp.Domain.Common.Auth;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Auth;

internal sealed class AppUserRepository : IAppUserRepository
{
    private const string SelectUser = """
        SELECT u.id, u.userid AS user_id, u.password_hash, u.must_change_password, u.username AS user_name,
               r.role_code, u.valid_flag, u.user_valid_dt, u.password_valid_dt, u.lang_code,
               u.password_changed_at, u.default_warehouse_id, u.failed_count, u.locked_until, u.last_login_at, u.last_login_ip,
               u.token_version, u.is_system_admin, u.company_id, c.company_code, c.name AS company_name,
               COALESCE(c.use_yn, true) AS company_active
        FROM sys_app_user u
        LEFT JOIN bc_company c ON c.id = u.company_id
        LEFT JOIN sys_role r ON r.id = u.role_id
        WHERE u.company_id = @CompanyId
        """;

    // A user is found only inside the company (TASK-CORE-092, BC-BR-017)
    private const string SelectByUserId = SelectUser + " AND u.userid = @UserId";
    private const string SelectById = SelectUser + " AND u.id = @Id";

    // FOR UPDATE OF u: lock only the user row, not the role row
    private const string LockByUserId = SelectByUserId + " FOR UPDATE OF u";
    private const string LockById = SelectById + " FOR UPDATE OF u";

    // Login state is not a change of user data: updated_at and updated_by stay, so my info saves do not get 409 (BC-BR-105)
    private const string UpdateLoginState = """
        UPDATE sys_app_user
        SET failed_count = @FailedCount, locked_until = @LockedUntil, last_login_at = @LastLoginAt, last_login_ip = @LastLoginIp,
            lang_code = COALESCE(@LangCode, lang_code)
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string UpdatePassword = """
        UPDATE sys_app_user
        SET password_hash = @PasswordHash, password_changed_at = @Now, must_change_password = false, password_valid_dt = NULL,
            token_version = token_version + 1, updated_at = @Now, updated_by = @AuditUser
        WHERE company_id = @CompanyId AND id = @Id
        """;

    // Assigned menus in use and their ancestors; an assigned menu with an ancestor not in use is dropped.
    // The M ancestors of the rest come back without full_access (app-shell.md 5). Depth is capped against a parent loop.
    // Only the signed-in company's role assignments and menus (TASK-CORE-093)
    private const string SelectMenus = """
        WITH RECURSIVE assigned AS (
            SELECT m.id, rm.full_access
            FROM sys_app_user u
            JOIN sys_role_menu rm ON rm.role_id = u.role_id AND rm.company_id = @CompanyId
            JOIN sys_menu m ON m.id = rm.menu_id AND m.company_id = @CompanyId
            WHERE u.company_id = @CompanyId AND u.id = @Id AND m.valid_flag = @ValidFlag
        ), ancestors AS (
            SELECT a.id AS menu_id, m.parent_menu_id AS ancestor_id, 1 AS depth
            FROM assigned a
            JOIN sys_menu m ON m.id = a.id AND m.company_id = @CompanyId
            WHERE m.parent_menu_id IS NOT NULL
            UNION ALL
            SELECT x.menu_id, p.parent_menu_id, x.depth + 1
            FROM ancestors x
            JOIN sys_menu p ON p.id = x.ancestor_id AND p.company_id = @CompanyId
            WHERE p.parent_menu_id IS NOT NULL AND x.depth < 10
        ), visible AS (
            SELECT a.id, a.full_access
            FROM assigned a
            WHERE NOT EXISTS (
                SELECT 1 FROM ancestors x JOIN sys_menu p ON p.id = x.ancestor_id AND p.company_id = @CompanyId
                WHERE x.menu_id = a.id AND p.valid_flag IS DISTINCT FROM @ValidFlag)
        ), groups AS (
            SELECT DISTINCT x.ancestor_id AS id
            FROM ancestors x
            JOIN visible v ON v.id = x.menu_id
            JOIN sys_menu p ON p.id = x.ancestor_id AND p.company_id = @CompanyId
            WHERE p.type = @GroupType AND NOT EXISTS (SELECT 1 FROM visible w WHERE w.id = x.ancestor_id)
        )
        SELECT m.menu_code, m.name, m.program_id, m.module, p.menu_code AS parent_menu_code, s.full_access, m.type
        FROM (SELECT id, full_access FROM visible UNION ALL SELECT id, NULL FROM groups) s
        JOIN sys_menu m ON m.id = s.id AND m.company_id = @CompanyId
        LEFT JOIN sys_menu p ON p.id = m.parent_menu_id AND p.company_id = @CompanyId
        WHERE m.company_id = @CompanyId
        ORDER BY m.menu_code
        """;

    // The company code people type at login, upper case (login.md "로그인 처리" 3). A company not in use is not found (BC-BR-323)
    private const string SelectCompanyByCode = "SELECT id, company_code, name FROM bc_company WHERE company_code = @CompanyCode AND use_yn";

    private const string SelectDefaultWarehouse = """
        SELECT w.id, w.warehouse_code, w.warehouse_name
        FROM sys_app_user u
        -- MM-BR-703: the user's warehouse while it is in use, otherwise the company default warehouse
        JOIN bc_warehouse w ON w.id = coalesce(
            (SELECT d.id FROM bc_warehouse d WHERE d.company_id = @CompanyId AND d.id = u.default_warehouse_id AND d.use_yn),
            (SELECT c.id FROM bc_warehouse c WHERE c.company_id = @CompanyId AND c.is_default))
        WHERE u.company_id = @CompanyId AND u.id = @Id
        """;

    public Task<LoginCompany?> FindCompanyByCodeAsync(string companyCode, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<LoginCompany>(new CommandDefinition(
            SelectCompanyByCode, new { CompanyCode = companyCode }, transaction, cancellationToken: cancellationToken));

    public Task<AppUser?> FindByUserIdAsync(string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryUserAsync(SelectByUserId, companyId, new { UserId = userId }, transaction, cancellationToken);

    public Task<AppUser?> FindByIdAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryUserAsync(SelectById, companyId, new { Id = id }, transaction, cancellationToken);

    public Task<AppUser?> LockByUserIdAsync(string userId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryUserAsync(LockByUserId, companyId, new { UserId = userId }, transaction, cancellationToken);

    public Task<AppUser?> LockByIdAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryUserAsync(LockById, companyId, new { Id = id }, transaction, cancellationToken);

    // The user row was read inside its company, so it carries the company
    public Task SaveLoginStateAsync(AppUser user, string? langCode, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateLoginState,
            user.CompanyId ?? throw new InvalidOperationException("A user without a company cannot sign in."),
            new
            {
                user.Id,
                user.FailedCount,
                user.LockedUntil,
                user.LastLoginAt,
                LastLoginIp = NullIfEmpty(user.LastLoginIp),
                LangCode = langCode,
            },
            transaction,
            cancellationToken));

    public Task ChangePasswordAsync(
        long id, string passwordHash, DateTimeOffset now, string auditUser, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdatePassword, companyId, new { Id = id, PasswordHash = passwordHash, Now = now, AuditUser = auditUser }, transaction, cancellationToken));

    public async Task<IReadOnlyList<AuthMenu>> FindMenusAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<AuthMenu>(CompanySql.Command(
            SelectMenus, companyId, new { Id = appUserId, ValidFlag = AppUser.ValidFlagUsed, MenuRules.GroupType }, transaction,
            cancellationToken))).AsList();

    public Task<AuthWarehouse?> FindDefaultWarehouseAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<AuthWarehouse>(
            CompanySql.Command(SelectDefaultWarehouse, companyId, new { Id = appUserId }, transaction, cancellationToken));

    private static Task<AppUser?> QueryUserAsync(
        string sql, long companyId, object parameters, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<AppUser>(CompanySql.Command(sql, companyId, parameters, transaction, cancellationToken));

    // database.md: 빈 문자열은 NULL로 저장한다
    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
