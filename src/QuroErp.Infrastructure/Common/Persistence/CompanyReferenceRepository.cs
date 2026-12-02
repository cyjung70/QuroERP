using System.Data;
using Dapper;
using QuroErp.Application.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Persistence;

/// <summary>Finds the referenced ids that are not in the company (TASK-CORE-088). Table names come from a fixed switch.</summary>
internal sealed class CompanyReferenceRepository : ICompanyReferenceRepository
{
    private const string MissingItems = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_item t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingCustomers = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_customer t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingVendors = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_vendor t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingWarehouses = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_warehouse t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingLocations = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_location t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingBusinessPlaces = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_business_place t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingTaxCodes = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM bc_tax_code t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingLots = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM mm_lot t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    private const string MissingPallets = """
        SELECT r.id FROM unnest(@Ids) AS r(id)
        WHERE NOT EXISTS (SELECT 1 FROM mm_pallet t WHERE t.id = r.id AND t.company_id = @CompanyId) ORDER BY r.id
        """;

    public async Task<IReadOnlyList<long>> FindMissingAsync(
        CompanyReference reference, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var sql = reference switch
        {
            CompanyReference.Item => MissingItems,
            CompanyReference.Customer => MissingCustomers,
            CompanyReference.Vendor => MissingVendors,
            CompanyReference.Warehouse => MissingWarehouses,
            CompanyReference.Location => MissingLocations,
            CompanyReference.BusinessPlace => MissingBusinessPlaces,
            CompanyReference.TaxCode => MissingTaxCodes,
            CompanyReference.Lot => MissingLots,
            CompanyReference.Pallet => MissingPallets,
            _ => throw new ArgumentOutOfRangeException(nameof(reference), reference, null),
        };
        if (ids.Count == 0)
        {
            return [];
        }
        var missing = await transaction.Connection!.QueryAsync<long>(
            CompanySql.Command(sql, companyId, new { Ids = ids.Distinct().ToArray() }, transaction, cancellationToken));
        return missing.ToList();
    }
}
