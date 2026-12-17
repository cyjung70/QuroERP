using System.Data;
using Dapper;
using QuroErp.Application.Common.Validation;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Infrastructure.Common.Validation;

/// <summary>Master ids of one company for the code value rule (BC-BR-681): a row of another company is missing.</summary>
internal sealed class CodeExistenceRepository : ICodeExistenceRepository
{
    // The query of each field; never built from request text
    private static readonly Dictionary<string, string> Queries = new(StringComparer.Ordinal)
    {
        [CodeFields.ItemId] = "SELECT id FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids)",
        [CodeFields.CustomerId] = "SELECT id FROM bc_customer WHERE company_id = @CompanyId AND id = ANY(@Ids)",
        [CodeFields.VendorId] = "SELECT id FROM bc_vendor WHERE company_id = @CompanyId AND id = ANY(@Ids)",
        [CodeFields.WarehouseId] = "SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND id = ANY(@Ids)",
    };

    public async Task<IReadOnlySet<long>> FindExistingIdsAsync(
        string field, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (!Queries.TryGetValue(field, out var sql))
        {
            throw new ArgumentException($"No master checks the field {field}.", nameof(field));
        }
        if (ids.Count == 0)
        {
            return new HashSet<long>();
        }
        var rows = await transaction.Connection!.QueryAsync<long>(
            CompanySql.Command(sql, companyId, new { Ids = ids.ToArray() }, transaction, cancellationToken));
        return rows.ToHashSet();
    }
}
