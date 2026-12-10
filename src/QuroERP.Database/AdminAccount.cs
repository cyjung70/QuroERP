using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace QuroERP.Database;

/// <summary>
/// 관리자 계정을 만들거나 비밀번호를 초기화한다 (security.md "비밀번호").
/// 비밀번호는 PasswordHasher(PBKDF2) 해시만 저장하고, 다음 로그인 때 변경을 강제한다.
/// The account belongs to the company named by its code, with that company's admin role (TASK-CORE-090, BC-BR-017).
/// The first account of an installation is the system admin (BC-BR-322); a reset keeps the flag as it is.
/// </summary>
public static class AdminAccount
{
    public const string RoleCode = "admin";
    public const string AuditUser = "system";

    /// <returns>새로 만들었으면 true, 이미 있어서 비밀번호를 초기화했으면 false.</returns>
    /// <exception cref="InvalidOperationException">No company with the code, or the company has no admin role.</exception>
    public static async Task<bool> CreateOrResetAsync(
        string connectionString, string userId, string password, string companyCode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrEmpty(password);
        var code = CompanySetup.NormalizeCompanyCode(companyCode)
            ?? throw new ArgumentException($"{CompanySetup.InvalidCompanyCode}: {companyCode}", nameof(companyCode));

        var passwordHash = new PasswordHasher<AdminUser>().HashPassword(new AdminUser(), password);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using (var find = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM bc_company WHERE company_code = @company_code)", connection))
        {
            find.Parameters.AddWithValue("company_code", code);
            if (await find.ExecuteScalarAsync(cancellationToken) is not true)
            {
                throw new InvalidOperationException($"회사 {code}가 없다. 먼저 --set-country로 회사를 만든다.");
            }
        }

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO sys_app_user (company_id, userid, password_hash, must_change_password, username, role_id, valid_flag, created_by,
                                      updated_by, is_system_admin)
            SELECT r.company_id, @userid, @password_hash, true, @userid, r.id, 'Y', @audit_user, @audit_user,
                   NOT EXISTS (SELECT 1 FROM sys_app_user a WHERE a.is_system_admin)
            FROM sys_role r
            WHERE r.role_code = @role_code AND r.company_id = (SELECT id FROM bc_company WHERE company_code = @company_code)
            ON CONFLICT (company_id, userid) DO UPDATE
               SET password_hash = EXCLUDED.password_hash,
                   must_change_password = true,
                   updated_at = now(),
                   updated_by = EXCLUDED.updated_by
            RETURNING (xmax = 0)
            """,
            connection);
        command.Parameters.AddWithValue("userid", userId);
        command.Parameters.AddWithValue("password_hash", passwordHash);
        command.Parameters.AddWithValue("audit_user", AuditUser);
        command.Parameters.AddWithValue("role_code", RoleCode);
        command.Parameters.AddWithValue("company_code", code);

        var inserted = await command.ExecuteScalarAsync(cancellationToken);
        return inserted switch
        {
            bool value => value,
            _ => throw new InvalidOperationException($"역할 '{RoleCode}'이 없다. 먼저 마이그레이션(Seed)을 적용한다."),
        };
    }

    /// <summary>PasswordHasher의 형식 인자. 해시 형식은 형식 인자와 관계없다.</summary>
    private sealed class AdminUser;
}
