using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Companies;

/// <summary>
/// The company service makes a second company with the first company's basic data and its own admin (TASK-CORE-090, BC-BR-301),
/// with the base currency and language chosen on the company management area, and lists every company (TASK-CORE-101).
/// The service commits, so this class has a schema of its own: the shared schema keeps one company.
/// </summary>
public class CompanyBasicDataServiceTests(AuthSchemaFixture db) : IClassFixture<AuthSchemaFixture>
{
    private static readonly CancellationToken None = CancellationToken.None;

    // Business keys of the basic data, the same in both companies
    private const string BasicData = """
        SELECT 'major ' || major_code FROM sys_code_major WHERE company_id = @Id
        UNION ALL SELECT 'minor ' || m.major_code || '.' || n.minor_code || ' ' || coalesce(t.name, '')
            FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id
            LEFT JOIN sys_code_minor_translation t ON t.minor_id = n.id AND t.lang_code = 'ko' WHERE n.company_id = @Id
        UNION ALL SELECT 'role ' || role_code FROM sys_role WHERE company_id = @Id
        UNION ALL SELECT 'menu ' || m.menu_code || ' < ' || coalesce(p.menu_code, '') FROM sys_menu m
            LEFT JOIN sys_menu p ON p.id = m.parent_menu_id WHERE m.company_id = @Id
        UNION ALL SELECT 'access ' || r.role_code || ' ' || m.menu_code FROM sys_role_menu x JOIN sys_role r ON r.id = x.role_id
            JOIN sys_menu m ON m.id = x.menu_id WHERE x.company_id = @Id
        UNION ALL SELECT 'label ' || label_type FROM bc_label_format WHERE company_id = @Id
        UNION ALL SELECT 'warehouse ' || w.warehouse_code || ' ' || l.location_code FROM bc_warehouse w
            JOIN bc_location l ON l.warehouse_id = w.id WHERE w.company_id = @Id
        ORDER BY 1
        """;

    [DatabaseFact, Trait("Id", "CORE-090-IT-07"), Trait("Rule", "BC-BR-301")]
    public async Task Create_SecondCompany_GetsTheFirstCompanysBasicData_AndAnAdminWhoMustChangeThePassword()
    {
        var first = db.Company.CompanyId;
        var before = await RowsAsync(BasicData, first);

        var created = await Service().CreateAsync(new NewCompany("ISO-KR", "Isolation KR", "KR", null, "admin"), "root", None);

        created.CompanyId.Should().NotBe(first);
        (await RowsAsync(BasicData, created.CompanyId)).Should().Equal(before).And.Contain("role admin").And.Contain("warehouse MAIN *");
        (await RowsAsync(BasicData, first)).Should().Equal(before, "the first company does not change");
        (await RowsAsync("SELECT tax_code FROM bc_tax_code WHERE company_id = @Id ORDER BY 1", created.CompanyId))
            .Should().Equal("NONE", "VAT0", "VAT10", "VATEX");
        (await RowsAsync("SELECT module || qty_decimals FROM sys_decimal_setting WHERE company_id = @Id ORDER BY 1", created.CompanyId))
            .Should().Equal("MM2", "SD0");

        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var admin = await db.Get<IAppUserRepository>().FindByUserIdAsync("admin", created.CompanyId, uow.Transaction, None);
        admin!.Id.Should().Be(created.AdminId);
        admin.MustChangePassword.Should().BeTrue();
        admin.RoleCode.Should().Be("admin");
        db.Get<IPasswordHashService>().Verify(admin.PasswordHash, created.TemporaryPassword).Should().BeTrue();
        (await db.Get<IAppUserRepository>().FindByUserIdAsync("admin", first, uow.Transaction, None)).Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "CORE-090-IT-08"), Trait("Rule", "BC-BR-301")]
    public async Task Create_CodeOfAnotherCompany_Is409()
    {
        _ = db.Company.CompanyId;

        var act = () => Service().CreateAsync(new NewCompany("main", "Again", "US", null, "admin"), "root", None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("BC-E-301");
    }

    [DatabaseFact, Trait("Id", "CORE-101-IT-01"), Trait("Rule", "BC-BR-301")]
    public async Task Create_WithChosenCurrencyAndLanguage_SavesThem_AndTheListShowsEveryCompany()
    {
        var first = db.Company.CompanyId;

        var created = await Service().CreateAsync(new NewCompany("ISO-K2", "Isolation K2", "KR", null, "admin", "USD", "en"), "root", None);

        (await RowsAsync("SELECT concat_ws(' ', country_code, base_currency_code, default_lang_code, time_zone) FROM bc_company WHERE id = @Id",
            created.CompanyId)).Should().Equal("KR USD en Asia/Seoul");
        var list = await Service().ListAsync(None);
        list.Should().Contain(c => c.Id == first).And.Contain(new CompanySummaryDto(created.CompanyId, "ISO-K2", "Isolation K2", "KR"));
        list.Select(c => c.CompanyCode).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }

    private CompanyBasicDataService Service() => new(
        db.Get<ICompanyBasicDataRepository>(), db.Get<ILocalizationRepository>(), db.Get<IAuthSettingRepository>(), db.Get<IPasswordHashService>(),
        new SystemAdminGuard(db.Get<IAppUserRepository>()), db.Get<IUnitOfWorkFactory>());

    private async Task<List<string>> RowsAsync(string sql, long companyId)
    {
        await using var connection = new Npgsql.NpgsqlConnection(db.ConnectionString);
        return [.. await connection.QueryAsync<string>(sql, new { Id = companyId })];
    }
}
