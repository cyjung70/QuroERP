using System.Data;
using Dapper;
using QuroErp.Application.Bc.Companies;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Companies;

/// <summary>
/// bc_company is shared (database.md "회사 키"); the new company's rows get its id. The basic data comes from the functions of
/// Schema 0431 that the install command calls too (TASK-CORE-090).
/// </summary>
public sealed class CompanyBasicDataRepository : ICompanyBasicDataRepository
{
    // The same lock as the install command (CompanySetup), so two creations cannot take one code
    private const string Lock = "SELECT pg_advisory_xact_lock(hashtext('bc_company'))";

    private const string SelectAll = "SELECT id, company_code, name, country_code, use_yn AS active FROM bc_company ORDER BY company_code";

    // bc_company is shared; each company's users are counted inside that company
    private const string LockStates = """
        SELECT c.id, c.company_code, c.use_yn AS active,
               EXISTS (SELECT 1 FROM sys_app_user u WHERE u.company_id = c.id AND u.is_system_admin) AS has_system_admin
        FROM bc_company c
        ORDER BY c.id
        FOR UPDATE OF c
        """;

    private const string UpdateActive = """
        UPDATE bc_company SET use_yn = @Active, updated_at = now(), updated_by = @UpdatedBy WHERE id = @CompanyId
        """;

    private const string RaiseTokenVersions = "UPDATE sys_app_user SET token_version = token_version + 1 WHERE company_id = @CompanyId";

    private const string CodeExists = "SELECT EXISTS (SELECT 1 FROM bc_company WHERE company_code = @CompanyCode)";

    private const string InsertCompany = """
        INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, date_format,
                                created_by, updated_by)
        VALUES (@CompanyCode, @Name, @CountryCode, @BaseCurrencyCode, @DefaultLangCode, @TimeZone, @DateFormat, @CreatedBy, @CreatedBy)
        RETURNING id
        """;

    private const string CreateBasicData = """
        SELECT sys_create_company_basic_data(@CompanyId);
        SELECT sys_add_country_tax_codes(@CompanyId, @CountryCode);
        """;

    private const string UpsertDecimalSetting = """
        INSERT INTO sys_decimal_setting (company_id, module, qty_decimals, rounding_mode, created_by, updated_by)
        VALUES (@CompanyId, @Module, @QtyDecimals, @RoundingMode, @CreatedBy, @CreatedBy)
        ON CONFLICT (company_id, module) DO UPDATE
           SET qty_decimals = EXCLUDED.qty_decimals, rounding_mode = EXCLUDED.rounding_mode, updated_at = now(),
               updated_by = EXCLUDED.updated_by
        """;

    private const string InsertAdmin = """
        INSERT INTO sys_app_user (company_id, userid, password_hash, must_change_password, username, role_id, valid_flag, created_by,
                                  updated_by)
        SELECT @CompanyId, @UserId, @PasswordHash, true, @UserId, r.id, 'Y', @CreatedBy, @CreatedBy
        FROM sys_role r
        WHERE r.company_id = @CompanyId AND r.role_code = 'admin'
        RETURNING id
        """;

    public Task LockAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(Lock, transaction: transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<CompanySummaryDto>> FindAllAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CompanySummaryDto>(
            new CommandDefinition(SelectAll, transaction: transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<CompanyState>> LockStatesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CompanyState>(
            new CommandDefinition(LockStates, transaction: transaction, cancellationToken: cancellationToken))];

    public Task SetActiveAsync(long companyId, bool active, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            UpdateActive, new { CompanyId = companyId, Active = active, UpdatedBy = updatedBy }, transaction, cancellationToken: cancellationToken));

    public Task RaiseTokenVersionsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(
            new CommandDefinition(RaiseTokenVersions, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public Task<bool> CodeExistsAsync(string companyCode, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            new CommandDefinition(CodeExists, new { CompanyCode = companyCode }, transaction, cancellationToken: cancellationToken));

    public Task<long> InsertCompanyAsync(NewCompanyRow company, string createdBy, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(new CommandDefinition(
            InsertCompany,
            new
            {
                company.CompanyCode,
                company.Name,
                company.CountryCode,
                company.BaseCurrencyCode,
                company.DefaultLangCode,
                company.TimeZone,
                company.DateFormat,
                CreatedBy = createdBy,
            },
            transaction, cancellationToken: cancellationToken));

    public async Task CreateBasicDataAsync(
        string countryCode, IReadOnlyList<DecimalSetting> decimals, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        await transaction.Connection!.ExecuteAsync(
            CompanySql.Command(CreateBasicData, companyId, new { CountryCode = countryCode }, transaction, cancellationToken));
        foreach (var setting in decimals)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                UpsertDecimalSetting, companyId,
                new { setting.Module, setting.QtyDecimals, RoundingMode = Rounding.ToCode(setting.RoundingMode), CreatedBy = createdBy },
                transaction, cancellationToken));
        }
    }

    public Task<long?> InsertAdminAsync(
        string userId, string passwordHash, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
            InsertAdmin, companyId, new { UserId = userId, PasswordHash = passwordHash, CreatedBy = createdBy }, transaction, cancellationToken));
}
