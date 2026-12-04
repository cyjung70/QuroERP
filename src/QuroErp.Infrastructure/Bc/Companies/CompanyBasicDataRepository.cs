using System.Data;
using Dapper;
using QuroErp.Application.Bc.Companies;
using QuroErp.Contracts.Bc.Companies;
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

    private const string SelectAll = "SELECT id, company_code, name, country_code FROM bc_company ORDER BY company_code";

    private const string CodeExists = "SELECT EXISTS (SELECT 1 FROM bc_company WHERE company_code = @CompanyCode)";

    private const string InsertCompany = """
        INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
        VALUES (@CompanyCode, @Name, @CountryCode, @BaseCurrencyCode, @DefaultLangCode, @TimeZone, @CreatedBy, @CreatedBy)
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
