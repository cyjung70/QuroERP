using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Vendor 10 (ACME SUPPLY) with one document of each type in November 2026, the Debit Memo stored negative; vendor 20 (BETA PARTS)
/// with one purchase order. The SQL is covered by VendorTransactionRepositoryTests on real PostgreSQL; this checks the filter it
/// is given and keeps the last one.
/// </summary>
public sealed class InMemoryVendorTransactionRepository : IVendorTransactionRepository
{
    private static readonly (long VendorId, VendorTransaction Document)[] Documents =
    [
        (10, new("PO", 1, "PO2611000001", new(2026, 11, 2), 1000m, "USD")),
        (10, new("GR", 2, "GR2611000001", new(2026, 11, 5), 1000m, "USD")),
        (10, new("SI", 3, "VI2611000001", new(2026, 11, 5), 1000m, "USD")),
        (10, new("VR", 4, "VI2611000002", new(2026, 11, 20), -100m, "USD")),
        (10, new("PY", 5, "CP2611000001", new(2026, 11, 30), 900m, "USD")),
        (20, new("PO", 6, "PO2611000002", new(2026, 11, 3), 50m, "USD")),
    ];

    /// <summary>The filter of the last read.</summary>
    public VendorTransactionFilter? LastFilter { get; private set; }

    public Task<string?> FindVendorNameAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(vendorId switch { 10 => "ACME SUPPLY", 20 => "BETA PARTS", _ => (string?)null });

    public Task<IReadOnlyList<VendorTransaction>> FindAsync(
        VendorTransactionFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<VendorTransaction>>(
        [
            .. Documents.Where(d => d.VendorId == filter.VendorId && d.Document.TransDt >= filter.From && d.Document.TransDt <= filter.To)
                .Select(d => d.Document),
        ]);
    }
}
