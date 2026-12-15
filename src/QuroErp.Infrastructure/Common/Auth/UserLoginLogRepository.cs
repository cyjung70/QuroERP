using System.Data;
using Dapper;
using QuroErp.Application.Common.Auth;
using QuroErp.Domain.Common.Auth;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Auth;

internal sealed class UserLoginLogRepository : IUserLoginLogRepository
{
    /// <summary>로그인 이력은 시스템이 쓴다. 감사 컬럼 작성자.</summary>
    public const string AuditUser = "system";

    private const string Insert = """
        INSERT INTO sys_user_login_log (company_id, log_dt, app_user_id, login_userid, ip_addr, success, event_type, result_code,
                                        user_agent, edition, license_state, client_type, created_by, updated_by)
        VALUES (@CompanyId, @LogDt, @AppUserId, @LoginUserId, @IpAddr, @Success, @EventType, @ResultCode, @UserAgent,
                @Edition, @LicenseState, @ClientType, @AuditUser, @AuditUser)
        """;

    public Task InsertAsync(UserLoginLog log, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert,
            companyId,
            new
            {
                log.LogDt,
                log.AppUserId,
                log.LoginUserId,
                IpAddr = NullIfEmpty(log.IpAddr),
                log.Success,
                log.EventType,
                log.ResultCode,
                UserAgent = NullIfEmpty(log.UserAgent),
                log.Edition,
                log.LicenseState,
                log.ClientType,
                AuditUser,
            },
            transaction,
            cancellationToken));

    // database.md: 빈 문자열은 NULL로 저장한다
    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
