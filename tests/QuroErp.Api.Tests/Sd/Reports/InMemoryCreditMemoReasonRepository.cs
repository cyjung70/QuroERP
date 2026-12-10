using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Credit Memos for the Credit Memo reason API tests: ALPHA TRADING with two (Broken and Wrong Order for −100; Broken for −50) and
/// BETA STORES with one (Exchange, −30), all USD at rate 1. The SQL is covered by CreditMemoReasonRepositoryTests on real
/// PostgreSQL; this checks the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryCreditMemoReasonRepository : ICreditMemoReasonRepository
{
    private static readonly CreditMemoReasonMemo[] Memos =
    [
        new(1, 10, "ALPHA TRADING", true, false, false, true, false, false, false, false, -100m, -100m, "USD", 1m),
        new(2, 10, "ALPHA TRADING", true, false, false, false, false, false, false, false, -50m, -50m, "USD", 1m),
        new(3, 20, "BETA STORES", false, false, false, false, false, false, false, true, -30m, -30m, "USD", 1m),
    ];

    /// <summary>The filter of the last read.</summary>
    public CreditMemoReasonFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<CreditMemoReasonMemo>> FindMemosAsync(
        CreditMemoReasonFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<CreditMemoReasonMemo>>(
            [.. Memos.Where(m => filter.CNamePrefix is null || m.CustomerName.StartsWith(filter.CNamePrefix, StringComparison.Ordinal))]);
    }
}
