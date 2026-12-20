using System.Collections.Concurrent;
using System.Data;
using Microsoft.Extensions.Logging;
using QuroErp.Application.Common.Mcp;
using QuroErp.Domain.Common.Mcp;

namespace QuroErp.Api.Tests;

/// <summary>sys_mcp_call_log in memory: each row with the company it was written in. <see cref="Fail"/> makes the INSERT throw.</summary>
public sealed class InMemoryMcpCallLogRepository : IMcpCallLogRepository
{
    public ConcurrentQueue<(McpCallLog Log, long CompanyId)> Rows { get; } = new();

    /// <summary>True: every INSERT throws, like a database that is down.</summary>
    public bool Fail { get; set; }

    public Task InsertAsync(McpCallLog log, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new InvalidOperationException("sys_mcp_call_log is not available.");
        }
        Rows.Enqueue((log, companyId));
        return Task.CompletedTask;
    }
}

/// <summary>One log event the test host wrote: level, event id, message and structured properties.</summary>
public sealed record CapturedLogEvent(
    LogLevel Level, EventId EventId, string Message, IReadOnlyList<KeyValuePair<string, object?>> Properties, Exception? Exception)
{
    public object? this[string name] => Properties.FirstOrDefault(p => p.Key == name).Value;
}
