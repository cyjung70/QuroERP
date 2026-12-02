using System.Data;
using QuroErp.Application.Common.DocumentNumbers;

namespace QuroErp.Api.Tests.Common;

/// <summary>sys_document_number in memory: the last number per (company, transaction type, period).</summary>
public sealed class InMemoryDocumentNumberRepository : IDocumentNumberRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(long, string, string), string> _last = [];

    public Task<string?> LockLastAsync(string transType, string period, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_last.GetValueOrDefault((companyId, transType, period)));
        }
    }

    public Task<bool> TryCreateAsync(
        string transType, string period, string firstNo, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_last.TryAdd((companyId, transType, period), firstNo));
        }
    }

    public Task SaveLastAsync(string transType, string period, string lastNo, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _last[(companyId, transType, period)] = lastNo;
            return Task.CompletedTask;
        }
    }
}
