using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Item 1 BOLT for the item transaction API tests: a purchase order, a shipment and its invoice, and a stock transfer, on days in
/// November 2026. The SQL is covered by ItemTransactionRepositoryTests on real PostgreSQL; this checks the period it is given.
/// </summary>
public sealed class InMemoryItemTransactionRepository : IItemTransactionRepository
{
    private static readonly ItemTransactionLine[] Lines =
    [
        new("PO", 1, "PO-0001", new(2026, 11, 1), "Vendor A", "MAIN", "USD", 10m, 100m),
        new("SH", 2, "SH-0001", new(2026, 11, 10), "Customer B", "MAIN", "USD", 3m, null, Price: 20m),
        new("IV", 3, "IV-0001", new(2026, 11, 10), "Customer B", "MAIN", "USD", 3m, 60m),
        new("TR", 4, "TR-0001", new(2026, 11, 15), null, "MAIN", null, 2m, 0m, Outbound: true),
        new("TR", 4, "TR-0001", new(2026, 11, 15), null, "SUB", null, 2m, 0m, Outbound: false),
    ];

    public Task<ItemTransactionItem?> FindItemAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(itemId == 1 ? new ItemTransactionItem(1, "BOLT", "Hex Bolt") : null);

    public Task<IReadOnlyList<ItemTransactionLine>> FindLinesAsync(
        long itemId, ItemTransactionPeriod period, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ItemTransactionLine>>(
            [.. Lines.Where(l => itemId == 1 && l.DocDt >= period.From && l.DocDt <= period.To)]);
}
