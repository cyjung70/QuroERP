using System.Data;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Api.Tests.Mm.Reports;

/// <summary>
/// Three vendors for the vendor center API tests: ALPHA SUPPLY (in use) with an invoice of 500 and a Debit Memo of −40, BETA PARTS
/// (in use, USD) with nothing due, and OLD MILL (not used) with an invoice of 75. The SQL is covered by VendorCenterRepositoryTests on
/// real PostgreSQL; this checks the filter it is given and keeps the last one.
/// </summary>
public sealed class InMemoryVendorCenterRepository : IVendorCenterRepository
{
    private static readonly (VendorCenterVendor Vendor, string Valid)[] Vendors =
    [
        (new(1, "ALPHA SUPPLY", null), "Y"),
        (new(2, "BETA PARTS", "USD"), "Y"),
        (new(3, "OLD MILL", null), "N"),
    ];

    private static readonly VendorCenterInvoice[] Invoices =
    [
        new(1, "INV", "OP", "USD", 500m),
        new(1, "DM", "OP", "USD", -40m),
        new(3, "INV", "PA", "USD", 75m),
    ];

    /// <summary>The filter of the last read.</summary>
    public VendorCenterFilter? LastFilter { get; private set; }

    public Task<IReadOnlyList<VendorCenterVendor>> FindVendorsAsync(
        VendorCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        LastFilter = filter;
        return Task.FromResult<IReadOnlyList<VendorCenterVendor>>([.. Vendors.Where(v => Matches(v, filter)).Select(v => v.Vendor)]);
    }

    public Task<IReadOnlyList<VendorCenterInvoice>> FindInvoicesAsync(
        VendorCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<VendorCenterInvoice>>(
            [.. Invoices.Where(i => Vendors.Any(v => v.Vendor.VendorId == i.VendorId && Matches(v, filter)))]);

    private static bool Matches((VendorCenterVendor Vendor, string Valid) vendor, VendorCenterFilter filter) =>
        (filter.NamePrefix is null || vendor.Vendor.VName.StartsWith(filter.NamePrefix, StringComparison.OrdinalIgnoreCase))
        && (filter.Valid is null || vendor.Valid == filter.Valid);
}
