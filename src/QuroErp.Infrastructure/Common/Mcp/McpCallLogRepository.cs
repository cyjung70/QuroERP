using System.Data;
using Dapper;
using QuroErp.Application.Common.Mcp;
using QuroErp.Domain.Common.Mcp;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Mcp;

/// <summary>sys_mcp_call_log (BC-BR-697): INSERT only, in the caller's company. No UPDATE or DELETE.</summary>
internal sealed class McpCallLogRepository : IMcpCallLogRepository
{
    private const string Insert = """
        INSERT INTO sys_mcp_call_log (company_id, app_user_id, api_client_id, tool_name, client_type, edition, license_state,
                                      row_count, truncated, duration_ms, result_code)
        VALUES (@CompanyId, @AppUserId, @ApiClientId, @ToolName, @ClientType, @Edition, @LicenseState,
                @RowCount, @Truncated, @DurationMs, @ResultCode)
        """;

    public Task InsertAsync(McpCallLog log, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert,
            companyId,
            new
            {
                log.AppUserId,
                log.ApiClientId,
                log.ToolName,
                log.ClientType,
                log.Edition,
                log.LicenseState,
                log.RowCount,
                log.Truncated,
                log.DurationMs,
                // database.md: an empty string is stored as NULL
                ResultCode = string.IsNullOrEmpty(log.ResultCode) ? null : log.ResultCode,
            },
            transaction,
            cancellationToken));
}
