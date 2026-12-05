using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Two customers for the open sales order API tests: ALPHA TRADING with an order of 10 × 100 that shipped 4, and BETA STORES with an
/// order of 1 × 30 (USD at rate 1). The SQL is covered by OpenSalesOrderRepositoryTests on real PostgreSQL; this checks the filter it
/// is given and keeps the last one.
/// </summary>
public sealed class InMemoryOpenSalesOrderRepository : IOpenSalesOrderRepository
{
    private static readonly DateOnly SoDt = new(2026, 12, 1);

    private static readonly OpenOrderLine[] Lines =
    [
        new(1, 10, "ALPHA TRADING", "SO0000001", SoDt, SoDt.AddDays(14), "BOLT", "Hex Bolt", 10m, 100m, 0m, 1000m, 1000m, "USD", 1m),
        new(2, 20, "BETA STORES", "SO0000002", SoDt, null, "NUT", "Nut", 1m, 30m, 0m, 30m, 30m, "USD", 1m),
    ];

    private static readonly OpenOrderShipment[] Shipments = [new(1, 4m, 100m, 0m)];

    /// <summary>The filter of the last read.</summary>
    public OpenOrderFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<OpenOrderLine>> FindLinesAsync(
        OpenOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<OpenOrderLine>>([.. Lines.Where(l => Matches(l, filter))]);
    }

    public Task<IReadOnlyList<OpenOrderShipment>> FindShipmentsAsync(
        OpenOrderFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OpenOrderShipment>>(
            [.. Shipments.Where(s => Lines.Any(l => l.SalesOrderLineId == s.SalesOrderLineId && Matches(l, filter)))]);

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Lines.FirstOrDefault(l => l.CustomerId == customerId)?.CustomerName);

    private static bool Matches(OpenOrderLine line, OpenOrderFilter filter) =>
        line.SoDt >= filter.From && line.SoDt <= filter.To
        && (filter.CNamePrefix is null || line.CustomerName.StartsWith(filter.CNamePrefix, StringComparison.Ordinal))
        && (filter.CustomerId is null || line.CustomerId == filter.CustomerId);
}
