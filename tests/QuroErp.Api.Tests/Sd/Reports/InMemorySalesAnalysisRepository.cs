using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Sales for the sales analysis API tests, all on 2026-12-01 in USD at rate 1: ALPHA TRADING (10) invoice IV0000001 of 10 BOLT × 10
/// (rep KIM) and Credit Memo CM0000001 of −2 BOLT, BETA STORES (20) invoice IV0000002 of 1 NUT × 30 without a rep. The SQL is
/// covered by SalesAnalysisRepositoryTests on real PostgreSQL; this checks the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemorySalesAnalysisRepository : ISalesAnalysisRepository
{
    private static readonly DateOnly Dt = new(2026, 12, 1);

    private static readonly SalesLine[] Lines =
    [
        new(1, 11, "IV", "IV0000001", Dt, 10, "ALPHA TRADING", "PARK", "KIM", 100, "BOLT", "Hex Bolt", "HW", 10m, 10m, 100m, 100m, "USD", 1m),
        new(2, 21, "CM", "CM0000001", Dt, 10, "ALPHA TRADING", "PARK", "KIM", 100, "BOLT", "Hex Bolt", "HW", -2m, 10m, -20m, -20m, "USD", 1m),
        new(3, 31, "IV", "IV0000002", Dt, 20, "BETA STORES", null, null, 200, "NUT", "Nut", "HW", 1m, 30m, 30m, 30m, "USD", 1m),
    ];

    private static readonly SalesItem[] Items = [new(100, "BOLT", "Hex Bolt", "HW", "Y", 5m), new(200, "NUT", "Nut", "HW", "N", 0m)];

    /// <summary>The filter of the last read.</summary>
    public SalesLineFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<SalesLine>> FindLinesAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<SalesLine>>([.. Lines.Where(l => Matches(l, filter))]);
    }

    public Task<IReadOnlyList<SalesOrderClassLine>> FindOrderLinesAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SalesOrderClassLine>>([new("HW", 12m, 150m, 150m, "USD", 1m)]);

    public Task<IReadOnlyList<SalesItem>> FindItemsAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SalesItem>>([.. Items.Where(i => filter.ItemClass is null || i.ItemClass == filter.ItemClass)]);

    public Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([.. Lines.Where(l => customerIds.Contains(l.CustomerId)).Select(l => l.CustomerName).Distinct()]);

    public Task<string?> FindItemCodeAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(i => i.ItemId == itemId)?.ItemCd);

    private static bool Matches(SalesLine line, SalesLineFilter filter) =>
        line.DnDt >= filter.From && line.DnDt <= filter.To
        && (filter.CNamePrefix is null || line.CustomerName.StartsWith(filter.CNamePrefix, StringComparison.Ordinal))
        && (filter.CustomerIds is null || filter.CustomerIds.Contains(line.CustomerId))
        && (filter.ItemClass is null || line.ItemClass == filter.ItemClass)
        && (filter.ItemId is null || line.ItemId == filter.ItemId);
}
