using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Common.Mcp;

namespace QuroErp.Application.Common.Mcp;

/// <summary>Saves one MCP tool call in its own transaction (mcp-server.md 5장, BC-BR-697).</summary>
public sealed class McpCallLogService(IMcpCallLogRepository repository, IUnitOfWorkFactory unitOfWork)
{
    /// <summary>Adds the row for <paramref name="log"/> in <paramref name="companyId"/>, the company of the caller's token or API key.</summary>
    public async Task RecordAsync(McpCallLog log, long companyId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        await repository.InsertAsync(log, companyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
    }
}
