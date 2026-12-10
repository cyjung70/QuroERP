using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// The KR purchase VAT lines of the API tests, all of the head office: ALPHA SUPPLY (10) with an invoice of a taxable line
/// (100,000 + 10,000) and a non-deductible taxable line (40,000 + 4,000), and a Debit Memo of −20,000 − 2,000; BETA PARTS (20)
/// with a zero rate line of 50,000 and an exempt line of 30,000. The SQL is covered by VatPurchaseRepositoryTests on real
/// PostgreSQL; this keeps the last filter it is given.
/// </summary>
public sealed class InMemoryVatPurchaseRepository : IVatPurchaseRepository
{
    private static readonly VatPurchaseLine[] Lines =
    [
        Line(1, "INV", 10, "ALPHA SUPPLY", "1234567891", "VAT_STANDARD", 100_000m, 10_000m, true),
        Line(1, "INV", 10, "ALPHA SUPPLY", "1234567891", "VAT_STANDARD", 40_000m, 4_000m, false),
        Line(2, "DM", 10, "ALPHA SUPPLY", "1234567891", "VAT_STANDARD", -20_000m, -2_000m, true),
        Line(3, "INV", 20, "BETA PARTS", "2208123459", "VAT_ZERO", 50_000m, 0m, true),
        Line(3, "INV", 20, "BETA PARTS", "2208123459", "VAT_EXEMPT", 30_000m, 0m, true),
    ];

    /// <summary>The filter of the last read.</summary>
    public VatPurchaseFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<VatPurchaseLine>> FindLinesAsync(
        VatPurchaseFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<VatPurchaseLine>>([.. Lines.Where(l => filter.VendorId is null || l.VendorId == filter.VendorId)]);
    }

    public Task<string?> FindVendorNameAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult(Lines.FirstOrDefault(l => l.VendorId == vendorId)?.VName);

    private static VatPurchaseLine Line(
        long invoiceId, string type, long vendorId, string vName, string regNo, string kind, decimal supply, decimal tax, bool deductible) =>
        new(invoiceId, type, 1, "HEAD OFFICE", "1018204207", vendorId, vName, regNo, 1m, kind, supply, tax, deductible);
}
