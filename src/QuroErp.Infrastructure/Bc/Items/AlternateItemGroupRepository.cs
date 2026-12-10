using System.Data;
using Dapper;
using QuroErp.Application.Bc.Items;
using QuroErp.Domain.Bc.Items;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Items;

/// <summary>Alternate item groups on bc_alternate_item_group (BC-UC-019).</summary>
internal sealed class AlternateItemGroupRepository : IAlternateItemGroupRepository
{
    // Group saves of one company wait for each other: codes are unique per company (TASK-CORE-095)
    private const string Lock = "SELECT pg_advisory_xact_lock(hashtext('bc_alternate_item_group:' || @CompanyId))";

    private const string SelectRows = """
        SELECT g.id, g.alt_item_group_cd, g.alt_item_group_name, g.class AS item_class,
               (SELECT count(*) FROM bc_item i WHERE i.company_id = @CompanyId AND i.alternate_item_group_id = g.id) AS item_count,
               g.updated_at
        FROM bc_alternate_item_group g
        WHERE g.company_id = @CompanyId
        """;

    // Code order as ordinal text, so the order does not depend on the database collation
    private const string Search = SelectRows + """

          AND (@ItemClass::varchar IS NULL OR g.class = @ItemClass)
          AND (@Pattern::varchar IS NULL OR g.alt_item_group_cd ILIKE @Pattern ESCAPE '\' OR g.alt_item_group_name ILIKE @Pattern ESCAPE '\')
        ORDER BY g.alt_item_group_cd COLLATE "C"
        LIMIT @Limit
        """;

    private const string SelectForUpdate = SelectRows + " AND g.id = ANY(@Ids) FOR UPDATE OF g";

    private const string SelectCodeOwners = "SELECT id, alt_item_group_cd FROM bc_alternate_item_group WHERE company_id = @CompanyId AND alt_item_group_cd = ANY(@Codes)";

    private const string Delete = "DELETE FROM bc_alternate_item_group WHERE company_id = @CompanyId AND id = ANY(@Ids)";

    // Codes are first moved aside (a trimmed code never starts with a space), so two rows can swap codes without hitting the unique key
    private const string Update = """
        UPDATE bc_alternate_item_group SET alt_item_group_cd = ' #' || id WHERE company_id = @CompanyId AND id = ANY(@Ids);
        UPDATE bc_alternate_item_group g
        SET alt_item_group_cd = r.code, alt_item_group_name = r.name, updated_at = now(), updated_by = @UserId
        FROM unnest(@Ids, @Codes, @Names) AS r (id, code, name)
        WHERE g.company_id = @CompanyId AND g.id = r.id;
        """;

    private const string Insert = """
        INSERT INTO bc_alternate_item_group (company_id, alt_item_group_cd, alt_item_group_name, class, created_by, updated_by)
        SELECT @CompanyId, code, name, @ItemClass, @UserId, @UserId FROM unnest(@Codes, @Names) AS r (code, name)
        """;

    public Task LockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, null, transaction, cancellationToken));

    public Task<IReadOnlyList<AlternateItemGroupRow>> SearchAsync(
        string? itemClass, string? keyword, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryAsync(
            Search,
            new { ItemClass = itemClass, Pattern = keyword is null ? null : "%" + EscapeLike(keyword) + "%", Limit = limit },
            companyId,
            transaction,
            cancellationToken);

    public Task<IReadOnlyList<AlternateItemGroupRow>> FindForUpdateAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryAsync(SelectForUpdate, new { Ids = ids.ToArray() }, companyId, transaction, cancellationToken);

    public async Task<IReadOnlyList<(long Id, string Code)>> FindCodeOwnersAsync(
        IReadOnlyCollection<string> codes, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string Code)>(CompanySql.Command(
            SelectCodeOwners, companyId, new { Codes = codes.ToArray() }, transaction, cancellationToken))).ToList();

    public Task DeleteAsync(IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(Delete, companyId, new { Ids = ids.ToArray() }, transaction, cancellationToken));

    public Task UpdateAsync(
        IReadOnlyList<(long Id, AlternateItemGroupFields Fields)> rows, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new
            {
                Ids = rows.Select(r => r.Id).ToArray(),
                Codes = rows.Select(r => r.Fields.AltItemGroupCd).ToArray(),
                Names = rows.Select(r => r.Fields.AltItemGroupName).ToArray(),
                UserId = updatedBy,
            },
            transaction,
            cancellationToken));

    public Task InsertAsync(
        IReadOnlyList<AlternateItemGroupFields> rows, string itemClass, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Insert,
            companyId,
            new
            {
                Codes = rows.Select(r => r.AltItemGroupCd).ToArray(),
                Names = rows.Select(r => r.AltItemGroupName).ToArray(),
                ItemClass = itemClass,
                UserId = createdBy,
            },
            transaction,
            cancellationToken));

    // Npgsql reads timestamptz as a UTC DateTime
    private static async Task<IReadOnlyList<AlternateItemGroupRow>> QueryAsync(
        string sql, object parameters, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string AltItemGroupCd, string AltItemGroupName, string ItemClass, long ItemCount, DateTime UpdatedAt)>(
            CompanySql.Command(sql, companyId, parameters, transaction, cancellationToken)))
        .Select(r => new AlternateItemGroupRow(
            r.Id, r.AltItemGroupCd, r.AltItemGroupName, r.ItemClass, r.ItemCount, new DateTimeOffset(DateTime.SpecifyKind(r.UpdatedAt, DateTimeKind.Utc))))
        .ToList();

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
