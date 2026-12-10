using DbUp.Engine.Output;
using FluentAssertions;
using Npgsql;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Tests.Common;

namespace QuroERP.Database.Tests;

/// <summary>Reads of a migrated schema with two companies (TASK-CORE-090).</summary>
internal static class Companies
{
    public const string Us = "MAIN";
    public const string Kr = "KRCO";

    /// <summary>The install order: migration (by the fixture), then a US and a KR company.</summary>
    public static async Task SetUpAsync(MigratedSchemaFixture db)
    {
        (await CompanySetup.SetCountryAsync(db.ConnectionString, "US", Us, "Quro US", null, CancellationToken.None)).Should().BeTrue();
        (await CompanySetup.SetCountryAsync(db.ConnectionString, "KR", " krco ", "Quro Korea", null, CancellationToken.None))
            .Should().BeTrue();
    }

    public static List<string> Rows(MigratedSchemaFixture db, string sql, string companyCode)
    {
        using var connection = db.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", Id(db, companyCode));
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
        }
        return rows;
    }

    public static long Id(MigratedSchemaFixture db, string companyCode)
    {
        using var connection = db.Open();
        using var command = new NpgsqlCommand("SELECT id FROM bc_company WHERE company_code = @code", connection);
        command.Parameters.AddWithValue("code", companyCode);
        return (long)command.ExecuteScalar()!;
    }

    public static void Execute(MigratedSchemaFixture db, string sql, string companyCode)
    {
        using var connection = db.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", Id(db, companyCode));
        command.ExecuteNonQuery();
    }

    public static List<string> Company(MigratedSchemaFixture db, string companyCode) =>
        Rows(db, "SELECT name, country_code, base_currency_code, default_lang_code, time_zone FROM bc_company WHERE id = @id", companyCode);

    public static List<string> TaxCodes(MigratedSchemaFixture db, string companyCode) =>
        Rows(db, "SELECT tax_code, tax_kind, rate::text FROM bc_tax_code WHERE company_id = @id ORDER BY tax_code", companyCode);

    // The basic data compared between companies: business keys only, the ids differ
    public static readonly string[] SeedQueries =
    [
        "SELECT major_code, use_yn FROM sys_code_major WHERE company_id = @id ORDER BY 1",
        """
        SELECT m.major_code, n.minor_code, n.sort_order, coalesce(n.attr1, ''), coalesce(n.attr2, '')
        FROM sys_code_minor n JOIN sys_code_major m ON m.id = n.major_id WHERE n.company_id = @id ORDER BY 1, 2
        """,
        """
        SELECT m.major_code, t.lang_code, t.name FROM sys_code_major_translation t JOIN sys_code_major m ON m.id = t.major_id
        WHERE m.company_id = @id ORDER BY 1, 2
        """,
        """
        SELECT m.major_code, n.minor_code, t.lang_code, t.name FROM sys_code_minor_translation t
        JOIN sys_code_minor n ON n.id = t.minor_id JOIN sys_code_major m ON m.id = n.major_id WHERE n.company_id = @id ORDER BY 1, 2, 3
        """,
        "SELECT role_code, sort_order FROM sys_role WHERE company_id = @id ORDER BY 1",
        """
        SELECT m.menu_code, m.name, m.type, m.program_id, m.module, p.menu_code, m.valid_flag FROM sys_menu m
        LEFT JOIN sys_menu p ON p.id = m.parent_menu_id WHERE m.company_id = @id ORDER BY 1
        """,
        """
        SELECT r.role_code, m.menu_code, x.full_access FROM sys_role_menu x JOIN sys_role r ON r.id = x.role_id
        JOIN sys_menu m ON m.id = x.menu_id WHERE x.company_id = @id ORDER BY 1, 2
        """,
        "SELECT label_type, output_kind, width_mm, height_mm, dpi, fields::text FROM bc_label_format WHERE company_id = @id ORDER BY 1",
    ];
}

/// <summary>Two companies by the install command: each has its own country values and the same basic data (TASK-CORE-090).</summary>
public class CompanyBasicDataTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    [DatabaseFact, Trait("Id", "CORE-090-IT-01"), Trait("Rule", "BC-BR-301"), Trait("Rule", "BC-BR-313"), Trait("Rule", "BC-BR-505")]
    public async Task UsAndKrCompanies_EachHaveTheirCountryValues_AndTheSameBasicData()
    {
        await Companies.SetUpAsync(db);

        Companies.Company(db, Companies.Us).Should().Equal("Quro US|US|USD|en|America/New_York");
        Companies.Company(db, Companies.Kr).Should().Equal("Quro Korea|KR|KRW|ko|Asia/Seoul");
        foreach (var (code, country) in new[] { (Companies.Us, "US"), (Companies.Kr, "KR") })
        {
            Companies.TaxCodes(db, code).Should().Equal(CountryProfiles.Get(country).DefaultTaxCodes
                .Select(t => $"{t.Code}|{t.Kind}|{t.Rate}").Order(StringComparer.Ordinal), "BC-BR-505 for {0}", code);
            Companies.Rows(db, "SELECT module, qty_decimals, rounding_mode FROM sys_decimal_setting WHERE company_id = @id ORDER BY 1", code)
                .Should().Equal("MM|2|HALF_UP", "SD|0|HALF_UP");
        }
        Companies.Rows(db, """
            SELECT t.tax_code, n.lang_code, n.name FROM bc_tax_code_translation n JOIN bc_tax_code t ON t.id = n.tax_code_id
            WHERE t.company_id = @id AND t.tax_code = 'VAT10' ORDER BY 2
            """, Companies.Kr).Should().Equal("VAT10|en|VAT 10%", "VAT10|ko|과세 10%");

        foreach (var query in Companies.SeedQueries)
        {
            var first = Companies.Rows(db, query, Companies.Us);
            first.Should().NotBeEmpty(query);
            Companies.Rows(db, query, Companies.Kr).Should().Equal(first, query);
        }

        // BC-BR-319 and the default warehouses with their system locations, under the new company's business place
        Companies.Rows(db, "SELECT business_place_name FROM bc_business_place WHERE company_id = @id AND is_default", Companies.Kr)
            .Should().Equal("Quro Korea");
        Companies.Rows(db, """
            SELECT w.warehouse_code, w.warehouse_type, w.is_default, l.location_code, p.company_id = w.company_id
            FROM bc_warehouse w JOIN bc_location l ON l.warehouse_id = w.id JOIN bc_business_place p ON p.id = w.business_place_id
            WHERE w.company_id = @id AND l.company_id = @id ORDER BY 1
            """, Companies.Kr).Should().Equal(Companies.Rows(db, """
            SELECT w.warehouse_code, w.warehouse_type, w.is_default, l.location_code, p.company_id = w.company_id
            FROM bc_warehouse w JOIN bc_location l ON l.warehouse_id = w.id JOIN bc_business_place p ON p.id = w.business_place_id
            WHERE w.company_id = @id AND l.company_id = @id ORDER BY 1
            """, Companies.Us)).And.HaveCount(2);
        Companies.Rows(db, "SELECT negative_stock_mode FROM mm_inventory_setting WHERE company_id = @id", Companies.Kr).Should().Equal("DENY");
    }
}

/// <summary>A country change of one company leaves the other company as it was (TASK-CORE-090).</summary>
public class CompanyCountryChangeTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    [DatabaseFact, Trait("Id", "CORE-090-IT-02"), Trait("Rule", "BC-BR-313")]
    public async Task CountryChange_OfOneCompany_KeepsItsOldTaxCodes_AndDoesNotTouchTheOther()
    {
        await Companies.SetUpAsync(db);
        var usBefore = Companies.Company(db, Companies.Us);
        var usTaxBefore = Companies.TaxCodes(db, Companies.Us);

        (await CompanySetup.SetCountryAsync(db.ConnectionString, "US", Companies.Kr, null, null, CancellationToken.None)).Should().BeFalse();

        Companies.Company(db, Companies.Kr).Should().Equal("Quro Korea|US|USD|en|America/New_York");
        Companies.TaxCodes(db, Companies.Kr).Select(r => r.Split('|')[0]).Should().Equal("EXEMPT", "NONE", "VAT0", "VAT10", "VATEX");
        Companies.Company(db, Companies.Us).Should().Equal(usBefore);
        Companies.TaxCodes(db, Companies.Us).Should().Equal(usTaxBefore);
    }

    [Theory, Trait("Id", "CORE-090-IT-03"), Trait("Rule", "BC-BR-301")]
    [InlineData("")]
    [InlineData("TOO-LONG-CODE")]
    [InlineData("BAD CODE")]
    public async Task BadCompanyCode_ThrowsBcE301(string companyCode)
    {
        var act = () => CompanySetup.SetCountryAsync("Host=unused", "KR", companyCode, "Quro", null, CancellationToken.None);

        var thrown = (await act.Should().ThrowAsync<ArgumentException>()).Which;
        thrown.Message.Should().StartWith("BC-E-301");
        thrown.ParamName.Should().Be("companyCode");
    }
}

/// <summary>Transactions of one company block only that company's country change (BC-BR-313, TASK-CORE-090).</summary>
public class CompanyCountryTransactionTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    [DatabaseFact, Trait("Id", "CORE-090-IT-04"), Trait("Rule", "BC-BR-313")]
    public async Task TransactionsOfOneCompany_BlockItsCountryChange_ButNotTheOthers()
    {
        await Companies.SetUpAsync(db);
        Companies.Execute(db, """
            INSERT INTO bc_exchange_rate (company_id, rate_dt, currency_code, rate, created_by, updated_by)
            VALUES (@id, DATE '2026-10-01', 'USD', 1400, 's', 's')
            """, Companies.Kr);

        var blocked = () => CompanySetup.SetCountryAsync(db.ConnectionString, "US", Companies.Kr, null, null, CancellationToken.None);

        await blocked.Should().ThrowAsync<InvalidOperationException>();
        Companies.Company(db, Companies.Kr).Single().Should().Contain("|KR|");
        (await CompanySetup.SetCountryAsync(db.ConnectionString, "KR", Companies.Us, null, null, CancellationToken.None)).Should().BeFalse();
        Companies.Company(db, Companies.Us).Single().Should().Contain("|KR|");
    }
}

/// <summary>The install order of the Tester database: migration, a company per country, an admin per company (TASK-CORE-090).</summary>
public class CompanyInstallOrderTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    [DatabaseFact, Trait("Id", "CORE-090-IT-05"), Trait("Rule", "BC-BR-017")]
    public async Task InstallOrder_MakesAnAdminInEachCompany_WithThatCompanysAdminRole()
    {
        await Companies.SetUpAsync(db);

        (await AdminAccount.CreateOrResetAsync(db.ConnectionString, "admin", "Init-Pass-1", Companies.Us, CancellationToken.None)).Should().BeTrue();
        (await AdminAccount.CreateOrResetAsync(db.ConnectionString, "admin", "Init-Pass-2", "krco", CancellationToken.None)).Should().BeTrue();
        (await AdminAccount.CreateOrResetAsync(db.ConnectionString, "admin", "Init-Pass-3", Companies.Kr, CancellationToken.None)).Should().BeFalse();

        foreach (var code in new[] { Companies.Us, Companies.Kr })
        {
            Companies.Rows(db, """
                SELECT u.userid, r.role_code, r.company_id = u.company_id, u.must_change_password FROM sys_app_user u
                JOIN sys_role r ON r.id = u.role_id WHERE u.company_id = @id
                """, code).Should().Equal("admin|admin|True|True");
        }
        var noCompany = () => AdminAccount.CreateOrResetAsync(db.ConnectionString, "admin", "Init-Pass-1", "NOPE", CancellationToken.None);
        await noCompany.Should().ThrowAsync<InvalidOperationException>();
    }
}

/// <summary>A migration after a company was made copies the new Seed rows to it, and not the rows it deleted (TASK-CORE-090).</summary>
public class CompanySeedSyncTests(MigratedSchemaFixture db) : IClassFixture<MigratedSchemaFixture>
{
    [DatabaseFact, Trait("Id", "CORE-090-IT-06")]
    public async Task Migration_CopiesNewSeedRowsToEveryCompany_ButNotRowsTheCompanyDeleted()
    {
        await Companies.SetUpAsync(db);
        Companies.Execute(db, """
            DELETE FROM sys_role_menu WHERE company_id = @id AND menu_id = (SELECT id FROM sys_menu WHERE company_id = @id AND menu_code = 'G2MM10');
            UPDATE sys_code_major SET use_yn = false WHERE company_id = @id AND major_code = 'UNIT';
            """, Companies.Kr);
        // A new Seed script: the first company gets a code with a translation and a menu with Full Access for admin
        Companies.Execute(db, """
            INSERT INTO sys_code_major (company_id, major_code, created_by, updated_by) VALUES (@id, 'NEW_SEED', 'system', 'system');
            INSERT INTO sys_code_major_translation (major_id, lang_code, name, created_by, updated_by)
            SELECT id, 'en', 'New seed', 'system', 'system' FROM sys_code_major WHERE company_id = @id AND major_code = 'NEW_SEED';
            INSERT INTO sys_menu (company_id, menu_code, name, type, program_id, module, parent_menu_id, valid_flag, created_by, updated_by)
            SELECT @id, 'G2NEW', 'New screen', 'P', '/mm/new', 'mm', g.id, 'Y', 'system', 'system'
            FROM sys_menu g WHERE g.company_id = @id AND g.menu_code = 'G2MM';
            INSERT INTO sys_role_menu (company_id, role_id, menu_id, full_access, created_by, updated_by)
            SELECT @id, r.id, m.id, 'Y', 'system', 'system' FROM sys_role r JOIN sys_menu m ON m.company_id = @id AND m.menu_code = 'G2NEW'
            WHERE r.company_id = @id AND r.role_code = 'admin';
            """, Companies.Us);

        SchemaLock.Upgrade(db.ConnectionString, includeDemo: false, db.Schema, new NoOpUpgradeLog()).Error.Should().BeNull("the migration succeeds");

        Companies.Rows(db, """
            SELECT m.major_code, t.name FROM sys_code_major m JOIN sys_code_major_translation t ON t.major_id = m.id
            WHERE m.company_id = @id AND m.major_code = 'NEW_SEED'
            """, Companies.Kr).Should().Equal("NEW_SEED|New seed");
        Companies.Rows(db, """
            SELECT m.menu_code, p.menu_code, r.role_code FROM sys_menu m JOIN sys_menu p ON p.id = m.parent_menu_id
            JOIN sys_role_menu x ON x.menu_id = m.id JOIN sys_role r ON r.id = x.role_id WHERE m.company_id = @id AND m.menu_code = 'G2NEW'
            """, Companies.Kr).Should().Equal("G2NEW|G2MM|admin");
        Companies.Rows(db, """
            SELECT x.id FROM sys_role_menu x JOIN sys_menu m ON m.id = x.menu_id WHERE x.company_id = @id AND m.menu_code = 'G2MM10'
            """, Companies.Kr).Should().BeEmpty("the company took the access away before the migration");
        Companies.Rows(db, "SELECT use_yn FROM sys_code_major WHERE company_id = @id AND major_code = 'UNIT'", Companies.Kr).Should().Equal("False");
    }
}
