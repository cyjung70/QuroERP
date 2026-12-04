using System.Data;
using Dapper;
using QuroErp.Application.Bc.Menus;
using QuroErp.Contracts.Bc.Menus;
using QuroErp.Domain.Bc.Menus;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Menus;

internal sealed class MenuRepository : IMenuRepository
{
    private const string Search = """
        SELECT m.id, m.menu_code, m.name, m.type, m.program_id, m.module, p.menu_code AS parent_menu_code, m.valid_flag, m.updated_at
        FROM sys_menu m
        LEFT JOIN sys_menu p ON p.id = m.parent_menu_id AND p.company_id = @CompanyId
        WHERE m.company_id = @CompanyId AND (@MenuCodePattern IS NULL OR m.menu_code LIKE @MenuCodePattern ESCAPE '\')
        ORDER BY m.menu_code
        """;

    private const string LockAll = "SELECT id, menu_code, type, parent_menu_id, updated_at FROM sys_menu WHERE company_id = @CompanyId ORDER BY id FOR UPDATE";

    private const string SelectAssigned = "SELECT DISTINCT menu_id FROM sys_role_menu WHERE company_id = @CompanyId AND menu_id = ANY(@Ids)";

    private const string Insert = """
        INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, valid_flag, created_by, updated_by)
        VALUES (@CompanyId, @MenuCode, @Name, @Type, @ProgramId, @Module, @ValidFlag, @By, @By)
        RETURNING id
        """;

    private const string Update = """
        UPDATE sys_menu
        SET name = @Name, type = @Type, program_id = @ProgramId, module = @Module, parent_menu_id = @ParentMenuId, valid_flag = @ValidFlag,
            updated_at = now(), updated_by = @By
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    private const string SetParent = "UPDATE sys_menu SET parent_menu_id = @ParentMenuId WHERE company_id = @CompanyId AND id = @Id";

    private const string Delete = "DELETE FROM sys_menu WHERE company_id = @CompanyId AND id = ANY(@Ids)";

    public async Task<IReadOnlyList<MenuDto>> SearchAsync(string? menuCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<MenuRow>(CompanySql.Command(
            Search, companyId, new { MenuCodePattern = menuCode is null ? null : EscapeLike(menuCode) + "%" }, transaction, cancellationToken)))
        .Select(r => r.ToDto()).ToList();

    public async Task<IReadOnlyList<MenuRecord>> LockAllAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string MenuCode, string? Type, long? ParentMenuId, DateTime UpdatedAt)>(
            CompanySql.Command(LockAll, companyId, null, transaction, cancellationToken)))
        .Select(r => new MenuRecord(r.Id, r.MenuCode, r.Type, r.ParentMenuId, Utc(r.UpdatedAt))).ToList();

    public async Task<IReadOnlySet<long>> FindAssignedAsync(
        IReadOnlyCollection<long> menuIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        menuIds.Count == 0
            ? new HashSet<long>()
            : (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
                SelectAssigned, companyId, new { Ids = menuIds.ToArray() }, transaction, cancellationToken))).ToHashSet();

    public Task<long> InsertAsync(string menuCode, MenuFields fields, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            Insert,
            companyId,
            new { MenuCode = menuCode, fields.Name, fields.Type, fields.ProgramId, fields.Module, fields.ValidFlag, By = createdBy },
            transaction,
            cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, MenuFields fields, long? parentMenuId, DateTimeOffset expectedUpdatedAt, string updatedBy,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new
            {
                Id = id,
                fields.Name,
                fields.Type,
                fields.ProgramId,
                fields.Module,
                ParentMenuId = parentMenuId,
                fields.ValidFlag,
                By = updatedBy,
                ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime,
            },
            transaction,
            cancellationToken)) == 1;

    public Task SetParentAsync(long id, long? parentMenuId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetParent, companyId, new { Id = id, ParentMenuId = parentMenuId }, transaction, cancellationToken));

    // One statement, so a deleted parent and its deleted children pass the parent foreign key together
    public Task DeleteAsync(IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? Task.CompletedTask
            : transaction.Connection!.ExecuteAsync(CompanySql.Command(Delete, companyId, new { Ids = ids.ToArray() }, transaction, cancellationToken));

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record MenuRow(
        long Id, string MenuCode, string? Name, string? Type, string? ProgramId, string? Module, string? ParentMenuCode, string? ValidFlag,
        DateTime UpdatedAt)
    {
        public MenuDto ToDto() => new(Id, MenuCode, Name, Type, ProgramId, Module, ParentMenuCode, ValidFlag, Utc(UpdatedAt));
    }
}
