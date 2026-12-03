using System.Data;
using Dapper;
using QuroErp.Application.Bc.FieldPolicies;
using QuroErp.Contracts.Bc.FieldPolicies;
using QuroErp.Domain.Bc.FieldPolicies;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.FieldPolicies;

internal sealed class FieldPolicyRepository : IFieldPolicyRepository
{
    private const string SelectAll = """
        SELECT id, field_key, state, default_value, label_key, updated_at, updated_by
        FROM bc_field_policy
        WHERE company_id = @CompanyId
        ORDER BY field_key
        """;

    private const string Upsert = """
        INSERT INTO bc_field_policy (company_id, field_key, state, default_value, label_key, created_by, updated_by)
        VALUES (@CompanyId, @FieldKey, @State, @DefaultValue, @LabelKey, @By, @By)
        ON CONFLICT (company_id, field_key) DO UPDATE
        SET state = EXCLUDED.state, default_value = EXCLUDED.default_value, label_key = EXCLUDED.label_key,
            updated_at = now(), updated_by = EXCLUDED.updated_by
        """;

    private const string Delete = "DELETE FROM bc_field_policy WHERE company_id = @CompanyId AND field_key = ANY(@FieldKeys)";

    public async Task<IReadOnlyList<FieldPolicyOverrideDto>> FindAllAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string FieldKey, string? State, string? DefaultValue, string? LabelKey, DateTime UpdatedAt,
            string UpdatedBy)>(CompanySql.Command(SelectAll, companyId, null, transaction, cancellationToken)))
        .Select(r => new FieldPolicyOverrideDto(
            r.Id, r.FieldKey, r.State, r.DefaultValue, r.LabelKey, new DateTimeOffset(DateTime.SpecifyKind(r.UpdatedAt, DateTimeKind.Utc)), r.UpdatedBy))
        .ToList();

    public Task UpsertAsync(string fieldKey, FieldPolicyEntry entry, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Upsert,
            companyId,
            new { FieldKey = fieldKey, entry.State, entry.DefaultValue, entry.LabelKey, By = updatedBy },
            transaction,
            cancellationToken));

    public Task DeleteAsync(IReadOnlyCollection<string> fieldKeys, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        fieldKeys.Count == 0
            ? Task.CompletedTask
            : transaction.Connection!.ExecuteAsync(CompanySql.Command(
                Delete, companyId, new { FieldKeys = fieldKeys.ToArray() }, transaction, cancellationToken));
}
