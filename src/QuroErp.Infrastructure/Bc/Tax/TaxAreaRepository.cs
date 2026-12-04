using System.Data;
using Dapper;
using QuroErp.Application.Bc.Tax;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Tax;

internal sealed class TaxAreaRepository : ITaxAreaRepository
{
    // Tax area saves of one company wait for each other until the transaction ends, so two saves cannot take the same code
    // (BC-BR-511); codes are unique per company (TASK-CORE-094)
    private const string Lock = "SELECT pg_advisory_xact_lock(hashtext('bc_tax_area:' || @CompanyId))";

    private const string Search = """
        SELECT a.id, a.tax_area_code, a.tax_area_name, a.state_code, r.effective_from, r.rate
        FROM bc_tax_area a
        LEFT JOIN LATERAL (
            SELECT effective_from, rate FROM bc_tax_area_rate
            WHERE company_id = @CompanyId AND tax_area_id = a.id AND effective_from <= @Today
            ORDER BY effective_from DESC
            LIMIT 1) r ON true
        WHERE a.company_id = @CompanyId
          AND (@Pattern::varchar IS NULL OR a.tax_area_code ILIKE @Pattern ESCAPE '\' OR a.tax_area_name ILIKE @Pattern ESCAPE '\')
          AND (@StateCode::varchar IS NULL OR a.state_code = @StateCode)
        ORDER BY a.tax_area_code
        LIMIT @Limit
        """;

    private const string Select = "SELECT id, tax_area_code, tax_area_name, state_code, updated_at FROM bc_tax_area WHERE company_id = @CompanyId AND id = @Id";

    private const string SelectRates = "SELECT effective_from, rate FROM bc_tax_area_rate WHERE company_id = @CompanyId AND tax_area_id = @Id ORDER BY effective_from";

    private const string SelectIdByCode = "SELECT id FROM bc_tax_area WHERE company_id = @CompanyId AND tax_area_code = @Code";

    private const string UsedByTaxCodes = "SELECT EXISTS (SELECT 1 FROM bc_tax_code WHERE company_id = @CompanyId AND tax_area_id = @Id)";

    private const string Insert = """
        INSERT INTO bc_tax_area (company_id, tax_area_code, tax_area_name, state_code, created_by, updated_by)
        VALUES (@CompanyId, @TaxAreaCode, @TaxAreaName, @StateCode, @By, @By)
        RETURNING id
        """;

    private const string Update = """
        UPDATE bc_tax_area
        SET tax_area_code = @TaxAreaCode, tax_area_name = @TaxAreaName, state_code = @StateCode, updated_at = now(), updated_by = @By
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    private const string DeleteOtherRates = "DELETE FROM bc_tax_area_rate WHERE company_id = @CompanyId AND tax_area_id = @Id AND effective_from <> ALL(@Dates::date[])";

    private const string UpsertRates = """
        INSERT INTO bc_tax_area_rate (company_id, tax_area_id, effective_from, rate, created_by, updated_by)
        SELECT @CompanyId, @Id, t.effective_from, t.rate, @By, @By FROM unnest(@Dates::date[], @Rates::numeric[]) AS t(effective_from, rate)
        ON CONFLICT (tax_area_id, effective_from) DO UPDATE
        SET rate = EXCLUDED.rate, updated_at = now(), updated_by = EXCLUDED.updated_by
        WHERE bc_tax_area_rate.rate <> EXCLUDED.rate
        """;

    private const string DeleteRates = "DELETE FROM bc_tax_area_rate WHERE company_id = @CompanyId AND tax_area_id = @Id";

    private const string Delete = "DELETE FROM bc_tax_area WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt";

    public Task LockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, null, transaction, cancellationToken));

    public async Task<IReadOnlyList<TaxAreaSummaryRecord>> SearchAsync(
        string? keyword, string? stateCode, DateOnly today, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<TaxAreaSummaryRecord>(CompanySql.Command(
            Search,
            companyId,
            new { Pattern = keyword is null ? null : "%" + EscapeLike(keyword) + "%", StateCode = stateCode, Today = today, Limit = limit },
            transaction,
            cancellationToken))).AsList();

    public async Task<TaxAreaRecord?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string TaxAreaCode, string TaxAreaName, string StateCode, DateTime UpdatedAt)>(
            CompanySql.Command(forUpdate ? Select + " FOR UPDATE" : Select, companyId, new { Id = id }, transaction, cancellationToken)))
        .Select(r => new TaxAreaRecord(
            r.Id, r.TaxAreaCode, r.TaxAreaName, r.StateCode, new DateTimeOffset(DateTime.SpecifyKind(r.UpdatedAt, DateTimeKind.Utc))))
        .SingleOrDefault();

    public async Task<IReadOnlyList<TaxAreaRate>> FindRatesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<TaxAreaRate>(CompanySql.Command(
            SelectRates, companyId, new { Id = id }, transaction, cancellationToken))).AsList();

    public Task<long?> FindIdByCodeAsync(string taxAreaCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
            SelectIdByCode, companyId, new { Code = taxAreaCode }, transaction, cancellationToken));

    public Task<bool> IsUsedByTaxCodesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(CompanySql.Command(
            UsedByTaxCodes, companyId, new { Id = id }, transaction, cancellationToken));

    public Task<long> InsertAsync(TaxAreaFields fields, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            Insert,
            companyId,
            new { fields.TaxAreaCode, fields.TaxAreaName, fields.StateCode, By = createdBy },
            transaction,
            cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, TaxAreaFields fields, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new
            {
                Id = id,
                fields.TaxAreaCode,
                fields.TaxAreaName,
                fields.StateCode,
                By = updatedBy,
                ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime,
            },
            transaction,
            cancellationToken)) == 1;

    public async Task SaveRatesAsync(long id, TaxAreaFields fields, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var dates = fields.Rates.Select(r => r.EffectiveFrom).ToArray();
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            DeleteOtherRates, companyId, new { Id = id, Dates = dates }, transaction, cancellationToken));
        if (dates.Length > 0)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                UpsertRates,
                companyId,
                new { Id = id, Dates = dates, Rates = fields.Rates.Select(r => r.Rate).ToArray(), By = updatedBy },
                transaction,
                cancellationToken));
        }
    }

    public async Task<bool> DeleteAsync(long id, DateTimeOffset expectedUpdatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(DeleteRates, companyId, new { Id = id }, transaction, cancellationToken));
        return await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime }, transaction, cancellationToken)) == 1;
    }

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
