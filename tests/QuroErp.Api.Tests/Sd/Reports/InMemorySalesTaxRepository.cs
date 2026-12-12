using System.Data;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Api.Tests.Sd.Reports;

/// <summary>
/// Sales Tax lines for the US Sales Tax API tests, all at rate 1 (the test company's base currency is KRW, 0 decimals): tax area 1
/// CA-LA (CA) with an invoice of 100 (tax 10) and a Credit Memo of −20 (tax −2), tax area 3 NY-NYC (NY) with an invoice of 300 (tax
/// 27), and a CA exempt invoice of 400 under certificate R-100. The SQL is covered by SalesTaxRepositoryTests on real PostgreSQL;
/// this keeps the last filter.
/// </summary>
public sealed class InMemorySalesTaxRepository : ISalesTaxRepository
{
    private static readonly SalesTaxLine[] Lines =
    [
        new(1, "IV", TaxKind.SalesTax, 1, "CA-LA", "Los Angeles", "CA", "CA", null, 1m, 100m, 10m),
        new(2, "CM", TaxKind.SalesTax, 1, "CA-LA", "Los Angeles", "CA", "CA", null, 1m, -20m, -2m),
        new(3, "IV", TaxKind.SalesTax, 3, "NY-NYC", "New York City", "NY", "NY", null, 1m, 300m, 27m),
        new(4, "IV", TaxKind.SalesTaxExempt, null, null, null, null, "CA", "R-100", 1m, 400m, 0m),
    ];

    /// <summary>The filter of the last read.</summary>
    public SalesTaxFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<SalesTaxLine>> FindLinesAsync(
        SalesTaxFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<SalesTaxLine>>(Lines);
    }

    public Task<string?> FindTaxAreaNameAsync(long taxAreaId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(taxAreaId switch
        {
            1 => "CA-LA Los Angeles",
            3 => "NY-NYC New York City",
            _ => (string?)null,
        });
}
