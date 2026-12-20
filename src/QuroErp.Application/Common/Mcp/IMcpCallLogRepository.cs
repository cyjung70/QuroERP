using System.Data;
using QuroErp.Domain.Common.Mcp;

namespace QuroErp.Application.Common.Mcp;

/// <summary>sys_mcp_call_log: rows are only added (BC-BR-697).</summary>
public interface IMcpCallLogRepository
{
    Task InsertAsync(McpCallLog log, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
