using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.GoodsReceipts;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Goods receipt GR0000001 of 10 BOLT and 1 FEE (a service), with orders of ALPHA TRADING (8 BOLT, 2 shipped) and BETA STORES
/// (3 BOLT, closed). The SQL is covered by BackOrderListRepositoryTests on real PostgreSQL; this keeps the last receipt number.
/// </summary>
public sealed class InMemoryBackOrderListRepository : IBackOrderListRepository
{
    public const string GrNo = "GR0000001";

    private static readonly DateOnly SoDt = new(2026, 12, 1);

    private static readonly BackOrderReceiptLine[] ReceiptLines =
    [
        new(1, "BOLT", "Hex Bolt", "INVENTORY", 10m),
        new(2, "FEE", "Handling", "SERVICE", 1m),
    ];

    private static readonly BackOrderOrderLine[] OrderLines =
    [
        new(1, 10, "ALPHA TRADING", 101, "SO0000001", SoDt, "RE", 8m, 2m),
        new(1, 20, "BETA STORES", 102, "SO0000002", SoDt, "CL", 3m, 0m),
        new(2, 10, "ALPHA TRADING", 101, "SO0000001", SoDt, "RE", 1m, 0m),
    ];

    /// <summary>The receipt number of the last read.</summary>
    public string? LastGrNo { get; private set; }

    public Task<IReadOnlyList<BackOrderReceiptLine>> FindReceiptLinesAsync(
        string grNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastGrNo = grNo;
        return Task.FromResult<IReadOnlyList<BackOrderReceiptLine>>(grNo == GrNo ? ReceiptLines : []);
    }

    public Task<IReadOnlyList<BackOrderOrderLine>> FindOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BackOrderOrderLine>>([.. OrderLines.Where(l => itemIds.Contains(l.ItemId))]);
}
