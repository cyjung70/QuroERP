using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// ALPHA TRADING (10) for the open balance API tests: a USD invoice of 500 with 150 paid and 10 discount (balance 340), a USD Credit
/// Memo of −20 and a KRW invoice of 1,350,000 (999.00 USD). BETA STORES (20) has no open document. The SQL is covered by
/// OpenBalanceRepositoryTests on real PostgreSQL; this checks the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryOpenBalanceRepository : IOpenBalanceRepository
{
    private static readonly Dictionary<long, string> Customers = new() { [10] = "ALPHA TRADING", [20] = "BETA STORES" };

    private static readonly (long CustomerId, OpenBalanceInvoice Document)[] Documents =
    [
        (10, new(1, "IV", "DN0000001", new(2026, 10, 2), 500m, 500m, 340m, "USD")),
        (10, new(2, "CM", "CM2611000001", new(2026, 11, 15), -20m, -20m, -20m, "USD")),
        (10, new(3, "IV", "DN0000003", new(2026, 11, 1), 1_350_000m, 999m, 1_350_000m, "KRW")),
    ];

    private static readonly OpenBalanceClearing[] Clearings = [new(1, ArClearingKind.Receipt, 150m, 10m)];

    /// <summary>The filter of the last read.</summary>
    public OpenBalanceFilter? LastFilter { get; private set; }

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Customers.GetValueOrDefault(customerId));

    public Task<IReadOnlyList<OpenBalanceInvoice>> FindDocumentsAsync(
        OpenBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<OpenBalanceInvoice>>([.. Documents.Where(d => Matches(d, filter)).Select(d => d.Document)]);
    }

    public Task<IReadOnlyList<OpenBalanceClearing>> FindClearingsAsync(
        OpenBalanceFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OpenBalanceClearing>>(
            [.. Clearings.Where(c => Documents.Any(d => d.Document.Id == c.DocumentId && Matches(d, filter)))]);

    private static bool Matches((long CustomerId, OpenBalanceInvoice Document) d, OpenBalanceFilter filter) =>
        d.CustomerId == filter.CustomerId && (filter.CurrencyCode is null || d.Document.CurrencyCode == filter.CurrencyCode);
}
