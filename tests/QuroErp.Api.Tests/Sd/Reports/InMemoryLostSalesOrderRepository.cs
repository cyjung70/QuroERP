using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Two closed order lines for the lost sales order API tests: a BOLT line (class HW) of 10 × 100 that shipped 4, and a CABLE line
/// (class EL) of 2 × 30 not shipped (USD at rate 1). The SQL is covered by LostSalesOrderRepositoryTests on real PostgreSQL; this
/// checks the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryLostSalesOrderRepository : ILostSalesOrderRepository
{
    private static readonly DateOnly SoDt = new(2026, 12, 1);

    private static readonly LostOrderLine[] Lines =
    [
        new(1, "HW", "BOLT", "Hex Bolt", "SO0000001", "ALPHA TRADING", SoDt, SoDt.AddDays(14), 25m, 10m, 100m, 0m, 1000m, 1000m, "USD", 1m),
        new(2, "EL", "CABLE", "Cable", "SO0000002", "BETA STORES", SoDt, null, 0m, 2m, 30m, 0m, 60m, 60m, "USD", 1m),
    ];

    private static readonly OpenOrderShipment[] Shipments = [new(1, 4m, 100m, 0m)];

    /// <summary>The filter of the last read.</summary>
    public LostOrderFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<LostOrderLine>> FindLinesAsync(
        LostOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<LostOrderLine>>([.. Lines.Where(l => Matches(l, filter))]);
    }

    public Task<IReadOnlyList<OpenOrderShipment>> FindShipmentsAsync(
        LostOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OpenOrderShipment>>(
            [.. Shipments.Where(s => Lines.Any(l => l.SalesOrderLineId == s.SalesOrderLineId && Matches(l, filter)))]);

    private static bool Matches(LostOrderLine line, LostOrderFilter filter) =>
        line.SoDt >= filter.From && line.SoDt <= filter.To
        && (filter.ItemClass is null || line.ItemClass == filter.ItemClass)
        && (filter.ItemCdPrefix is null || (line.ItemCd ?? "").StartsWith(filter.ItemCdPrefix, StringComparison.Ordinal));
}
