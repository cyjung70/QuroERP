using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// The KR sales VAT lines of the API tests, all of the head office: ALPHA TRADING (10, business) with an invoice of two taxable
/// lines (100,000 + 10,000 and 50,000 + 5,000) and a Credit Memo of −20,000 − 2,000; BETA EXPORT (20, business) with a zero rate
/// line of 80,000 and an exempt line of 30,000; HONG GILDONG (30, individual) with a taxable line of 40,000 + 4,000. The SQL is
/// covered by VatSalesRepositoryTests on real PostgreSQL; this keeps the last filter it is given.
/// </summary>
public sealed class InMemoryVatSalesRepository : IVatSalesRepository
{
    private static readonly VatSalesLine[] Lines =
    [
        Line(1, "IV", "IV0001", "2026-10-05", 10, "ALPHA TRADING", "BUSINESS", "1234567891", "KIM", "VAT_STANDARD", "WIDGET A", 100_000m, 10_000m),
        Line(1, "IV", "IV0001", "2026-10-05", 10, "ALPHA TRADING", "BUSINESS", "1234567891", "KIM", "VAT_STANDARD", "WIDGET B", 50_000m, 5_000m),
        Line(2, "CM", "CM0002", "2026-10-20", 10, "ALPHA TRADING", "BUSINESS", "1234567891", "KIM", "VAT_STANDARD", "WIDGET A", -20_000m, -2_000m),
        Line(3, "IV", "IV0003", "2026-11-02", 20, "BETA EXPORT", "BUSINESS", "2208123459", "LEE", "VAT_ZERO", "PUMP", 80_000m, 0m),
        Line(3, "IV", "IV0003", "2026-11-02", 20, "BETA EXPORT", "BUSINESS", "2208123459", "LEE", "VAT_EXEMPT", "BOOK", 30_000m, 0m),
        Line(4, "IV", "IV0004", "2026-11-10", 30, "HONG GILDONG", "INDIVIDUAL", null, null, "VAT_STANDARD", "WIDGET A", 40_000m, 4_000m),
    ];

    /// <summary>The filter of the last read.</summary>
    public VatSalesFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<VatSalesLine>> FindLinesAsync(
        VatSalesFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<VatSalesLine>>([.. Lines.Where(l => filter.CustomerId is null || l.CustomerId == filter.CustomerId)]);
    }

    public Task<string?> FindCustomerNameAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Lines.FirstOrDefault(l => l.CustomerId == customerId)?.CName);

    private static VatSalesLine Line(
        long invoiceId, string type, string dnNo, string dnDt, long customerId, string cName, string party, string? regNo, string? ceo,
        string kind, string item, decimal supply, decimal tax) =>
        new(invoiceId, type, dnNo, DateOnly.Parse(dnDt, System.Globalization.CultureInfo.InvariantCulture), 1, "HEAD OFFICE", "1018204207",
            customerId, cName, party, regNo, ceo, 1m, kind, item, supply, tax);
}
