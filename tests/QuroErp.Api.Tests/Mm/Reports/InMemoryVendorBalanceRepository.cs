using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Two vendors for the vendor balance API tests: ACME PARTS (10) with a USD invoice of 500 dated 2026-11-01 that has 160 paid, a
/// paid-up USD invoice, a KRW invoice of 1,350,000 (999.00 USD) and a USD Debit Memo of −20; BOLT WORKS (20) with a USD invoice
/// of 30 dated 2026-12-01. The SQL is covered by VendorBalanceRepositoryTests on real PostgreSQL; this checks the filter it is
/// given and keeps the last one.
/// </summary>
public sealed class InMemoryVendorBalanceRepository : IVendorBalanceRepository
{
    private static readonly VendorBalanceDocument[] Documents =
    [
        new(1, 10, "ACME PARTS", "INV", "VI2611000001", "AP-1", new(2026, 11, 1), new(2026, 12, 1), 500m, 160m, 340m, 500m, "USD"),
        new(2, 10, "ACME PARTS", "INV", "VI2611000002", "AP-2", new(2026, 11, 2), new(2026, 12, 2), 80m, 80m, 0m, 80m, "USD"),
        new(3, 10, "ACME PARTS", "INV", "VI2611000003", "AP-3", new(2026, 11, 3), new(2026, 12, 3), 1_350_000m, 0m, 1_350_000m, 999m, "KRW"),
        new(4, 10, "ACME PARTS", "DM", "VI2611000004", "AP-4", new(2026, 11, 10), new(2026, 11, 10), -20m, 0m, -20m, -20m, "USD"),
        new(5, 20, "BOLT WORKS", "INV", "VI2612000001", "BW-1", new(2026, 12, 1), new(2026, 12, 31), 30m, 0m, 30m, 30m, "USD"),
    ];

    /// <summary>The filter of the last read.</summary>
    public VendorBalanceFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<VendorBalanceDocument>> FindDocumentsAsync(
        VendorBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<VendorBalanceDocument>>([.. Documents.Where(d =>
            d.InvoiceDt >= filter.From && d.InvoiceDt <= filter.To
            && (filter.VNamePrefix is null || d.VendorName.StartsWith(filter.VNamePrefix, StringComparison.Ordinal))
            && (filter.CurrencyCode is null || d.CurrencyCode == filter.CurrencyCode)
            && (filter.VendorIds is null || filter.VendorIds.Contains(d.VendorId)))]);
    }

    public Task<IReadOnlyList<string>> FindVendorNamesAsync(
        IReadOnlyList<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(
            [.. Documents.Where(d => vendorIds.Contains(d.VendorId)).Select(d => d.VendorName).Distinct().Order(StringComparer.Ordinal)]);
}
