using System.Globalization;
using DbUp;
using DbUp.Engine;
using DbUp.Engine.Output;
using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// 0424_company_key (TASK-CORE-087): every company table has company_id → bc_company (database.md "회사 키"), migrated data keeps
/// its rows with the existing company, the other tables are recreated, and a database already holding demo data gets it back.
/// Real PostgreSQL; each test works in its own schema.
/// </summary>
public sealed class CompanyKeyMigrationTests : IDisposable
{
    private const string Script = "0424_company_key.sql";

    /// <summary>Tables read before a company is chosen (database.md "회사 키"). They and *_translation tables have no company key.</summary>
    private static readonly string[] SharedTables = ["bc_company", "sys_language", "sys_auth_setting", "bc_country_decimal", "bc_currency"];

    /// <summary>Tables whose migrated rows stay; they get company_id as their last column.</summary>
    private static readonly string[] KeptTables =
    [
        "bc_exchange_rate", "sys_code_major", "sys_code_minor", "sys_menu", "sys_role_menu", "sys_role", "sys_app_user",
        "sys_user_login_log", "sys_password_history", "sys_auto_login_token", "sd_sales_order_closing", "sys_api_client",
    ];

    private readonly string _schema = $"t_{Guid.NewGuid():N}";
    private readonly string _connectionString = "";

    public CompanyKeyMigrationTests()
    {
        if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
        {
            return;
        }
        _connectionString = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { SearchPath = _schema }.ToString();
        Execute(TestDatabase.ConnectionString, $"CREATE SCHEMA {_schema}");
    }

    [DatabaseFact, Trait("Id", "CORE-087-IT-01")]
    public void EveryCompanyTable_HasCompanyIdReferencingTheCompany_RightAfterIdWhenRecreated()
    {
        DatabaseMigrator.Upgrade(_connectionString, includeDemo: false, _schema, new NoOpUpgradeLog()).Successful.Should().BeTrue();

        var tables = Rows("""
            SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = current_schema() AND c.relkind = 'r' AND c.relname NOT LIKE 'schemaversions%' ORDER BY 1
            """);
        var companyTables = tables.Where(t => !SharedTables.Contains(t) && !t.EndsWith("_translation", StringComparison.Ordinal)).ToList();
        var keyed = Rows("""
            SELECT a.attrelid::regclass::text FROM pg_attribute a
            JOIN pg_constraint f ON f.conrelid = a.attrelid AND f.contype = 'f' AND f.conkey = ARRAY[a.attnum]
                                AND f.confrelid = 'bc_company'::regclass
            WHERE a.attname = 'company_id' AND NOT a.attisdropped AND format_type(a.atttypid, a.atttypmod) = 'bigint'
            """);
        var afterId = Rows("""
            SELECT a.attrelid::regclass::text FROM pg_attribute a
            WHERE a.attname = 'company_id' AND NOT a.attisdropped
              AND a.attnum = (SELECT min(b.attnum) FROM pg_attribute b WHERE b.attrelid = a.attrelid AND b.attnum > 1 AND NOT b.attisdropped)
              AND EXISTS (SELECT 1 FROM pg_attribute i WHERE i.attrelid = a.attrelid AND i.attnum = 1 AND i.attname = 'id')
            """);

        // A new table without the company key fails here unless it is shared or a translation table
        companyTables.Except(keyed).Should().BeEmpty("every company table needs company_id bigint → bc_company");
        tables.Except(companyTables).Intersect(keyed).Should().BeEmpty("shared and translation tables have no company key");
        companyTables.Except(KeptTables).Except(afterId).Should().BeEmpty("a recreated table has company_id right after id");
    }

    [DatabaseFact, Trait("Id", "CORE-087-IT-02")]
    public void MigratedRows_GetTheCompany_AndRecreatedTablesKeepOnlyTheirSystemRows()
    {
        using var schema = new ScratchSchema();
        schema.ApplySchemaScriptsBefore(Script);
        schema.Execute("""
            INSERT INTO bc_company (id, company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES (5, 'MAIN', 'Quro', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't');
            INSERT INTO sys_role (id, role_code, created_by, updated_by) VALUES (1, 'admin', 't', 't');
            INSERT INTO bc_warehouse (id, warehouse_code, warehouse_name, business_place_id, created_by, updated_by)
            SELECT 900, 'W02', 'Second', id, 't', 't' FROM bc_business_place WHERE is_default;
            INSERT INTO sys_app_user (userid, password_hash, role_id, default_warehouse_id, created_by, updated_by)
            VALUES ('kim', 'h', 1, 900, 't', 't'), ('lee', 'h', 1, (SELECT id FROM bc_warehouse WHERE is_default), 't', 't');
            INSERT INTO bc_item (item_cd, created_by, updated_by) VALUES ('BOLT', 't', 't');
            """);

        schema.ApplySchemaScript(Script);

        schema.Rows("SELECT concat_ws(' ', userid, company_id, coalesce(default_warehouse_id::text, '-') = '-') FROM sys_app_user ORDER BY userid")
            .Should().Equal("kim 5 t", "lee 5 f");
        schema.Rows("SELECT count(*)::text FROM bc_item").Should().Equal("0");
        schema.Rows("SELECT concat_ws(' ', warehouse_type, is_default, company_id) FROM bc_warehouse ORDER BY id").Should().Equal("NORMAL t 5", "CONSIGNMENT f 5");
        schema.Rows("SELECT concat_ws(' ', location_code, company_id) FROM bc_location").Should().Equal("* 5", "* 5");
        schema.Rows("SELECT count(*)::text FROM bc_business_place WHERE is_default AND company_id = 5").Should().Equal("1");
        schema.Rows("SELECT count(*)::text FROM sys_role WHERE company_id = 5").Should().Equal("1");
        // A new row gets the company from the transition default
        schema.Execute("INSERT INTO bc_item (item_cd, created_by, updated_by) VALUES ('NUT', 't', 't')");
        schema.Rows("SELECT company_id::text FROM bc_item").Should().Equal("5");
        // Business keys have their company version next to the old key
        schema.Rows("""
            SELECT conname FROM pg_constraint WHERE connamespace = current_schema()::regnamespace AND conname IN ('uq_bc_item_company_id_item_cd', 'uq_sys_app_user_company_id_userid',
                'uq_sys_menu_company_id_menu_code', 'uq_bc_item_item_cd') ORDER BY 1
            """).Should().Equal("uq_bc_item_company_id_item_cd", "uq_bc_item_item_cd", "uq_sys_app_user_company_id_userid",
            "uq_sys_menu_company_id_menu_code");
    }

    [DatabaseFact, Trait("Id", "CORE-087-IT-03")]
    public async Task NoCompany_MigrationRuns_AndTheFirstCompanyTakesOverRowsWithoutOne()
    {
        DatabaseMigrator.Upgrade(_connectionString, includeDemo: false, _schema, new NoOpUpgradeLog()).Successful.Should().BeTrue();
        using (var connection = Open())
        {
            Scalar(connection, "SELECT count(*) FROM sys_menu WHERE company_id IS NULL").Should().BeGreaterThan(0, "the Seed ran before any company");
        }

        await CompanySetup.SetCountryAsync(_connectionString, "KR", "MAIN", "Quro", null, CancellationToken.None);

        using var after = Open();
        var tables = Rows("SELECT table_name FROM information_schema.columns WHERE table_schema = current_schema() AND column_name = 'company_id'");
        tables.Sum(t => Scalar(after, $"SELECT count(*) FROM {t} WHERE company_id IS NULL")).Should().Be(0);
        Scalar(after, "SELECT count(*) FROM sys_menu WHERE company_id = (SELECT id FROM bc_company)").Should().BeGreaterThan(0);
    }

    [DatabaseFact, Trait("Id", "CORE-087-IT-04")]
    public void DatabaseWithDemoData_GetsTheDemoDataBack_WithTheCompany_AndRunsNothingTheSecondTime()
    {
        // A database as it was before: Schema up to 0423, every Seed, a company and the demo scripts up to 0921
        Deploy(DatabaseMigrator.JournalTable, name => IsBefore(name, "Schema", Script) || name.StartsWith(DatabaseMigrator.ResourcePrefix("Seed"), StringComparison.Ordinal));
        Execute(_connectionString, """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES ('MAIN', 'Quro', 'US', 'USD', 'en', 'America/New_York', 't', 't')
            """);
        Deploy(DatabaseMigrator.DemoJournalTable, name => IsBefore(name, "Demo", "0922_demo_company_key.sql"));

        var result = DatabaseMigrator.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());
        var rerun = DatabaseMigrator.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        result.Scripts.Select(s => s.Name).Should().Contain(n => n.EndsWith("0901_demo_bc_vendor.sql", StringComparison.Ordinal));
        rerun.Scripts.Should().BeEmpty();
        using var connection = Open();
        Scalar(connection, "SELECT count(*) FROM bc_vendor WHERE v_name = 'MAPLE LEAF SUPPLY' AND company_id = (SELECT id FROM bc_company)").Should().Be(1);
        Scalar(connection, "SELECT count(*) FROM bc_item WHERE item_cd LIKE 'DEMO-%' AND company_id IS NULL").Should().Be(0);
        Scalar(connection, "SELECT count(*) FROM bc_item WHERE item_cd LIKE 'DEMO-%'").Should().BeGreaterThan(0);
    }

    [DatabaseFact, Trait("Id", "CORE-087-IT-05")]
    public void NewDemoInstallation_LeavesTheDemoScriptsApplied_Once()
    {
        var result = DatabaseMigrator.Upgrade(_connectionString, includeDemo: true, _schema, new NoOpUpgradeLog());

        result.Successful.Should().BeTrue(result.Error?.Message);
        result.Scripts.Count(s => s.Name.EndsWith("0901_demo_bc_vendor.sql", StringComparison.Ordinal)).Should().Be(1);
        using var connection = Open();
        Scalar(connection, "SELECT count(*) FROM bc_vendor WHERE v_name = 'MAPLE LEAF SUPPLY'").Should().Be(1);
    }

    [DatabaseFact, Trait("Id", "CORE-089-IT-02")]
    public void DocumentNumbers_AreUniquePerCompanyOnly_AndCountersWithoutACompanyStillCannotRepeat()
    {
        DatabaseMigrator.Upgrade(_connectionString, includeDemo: false, _schema, new NoOpUpgradeLog()).Successful.Should().BeTrue();

        // Every key on a document number or the counter has the company in it (0425 dropped the one-column keys)
        Rows("""
            SELECT c.conname FROM pg_constraint c
            WHERE c.connamespace = current_schema()::regnamespace AND c.contype = 'u'
              AND c.conname ~ '_(cls_ap_no|assembly_no|gi_no|document_no|gr_no|ret_no|pallet_no|po_no|ps_no|ct_no|transfer_no|invoice_no|ur_no|cls_ar_no|mrp_no|prod_no|dn_no|so_no|ship_no|trans_type_period)$'
              AND c.conname NOT LIKE '%company_id%'
            """).Should().BeEmpty();
        Execute(_connectionString, """
            INSERT INTO bc_company (id, company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES (1, 'A', 'A', 'US', 'USD', 'en', 'UTC', 't', 't'), (2, 'B', 'B', 'KR', 'KRW', 'ko', 'Asia/Seoul', 't', 't');
            INSERT INTO sys_document_number (company_id, trans_type, period, trans_no, created_by, updated_by)
            VALUES (1, 'PO', '2612', 'PO2612000001', 't', 't'), (2, 'PO', '2612', 'PO2612000001', 't', 't'),
                   (NULL, 'GR', '2612', 'GR2612000001', 't', 't');
            """);

        var sameCompany = () => Execute(_connectionString, """
            INSERT INTO sys_document_number (company_id, trans_type, period, trans_no, created_by, updated_by)
            VALUES (1, 'PO', '2612', 'PO2612000009', 't', 't')
            """);
        var noCompanyTwice = () => Execute(_connectionString, """
            INSERT INTO sys_document_number (company_id, trans_type, period, trans_no, created_by, updated_by)
            VALUES (NULL, 'GR', '2612', 'GR2612000009', 't', 't')
            """);

        sameCompany.Should().Throw<PostgresException>().Which.ConstraintName.Should().Be("uq_sys_document_number_company_id_trans_type_period");
        noCompanyTwice.Should().Throw<PostgresException>().Which.ConstraintName.Should().Be("uq_sys_document_number_company_id_trans_type_period");
    }

    public void Dispose()
    {
        if (_connectionString.Length > 0)
        {
            Execute(TestDatabase.ConnectionString!, $"DROP SCHEMA {_schema} CASCADE");
        }
    }

    private static bool IsBefore(string resource, string folder, string script)
    {
        var prefix = DatabaseMigrator.ResourcePrefix(folder);
        return resource.StartsWith(prefix, StringComparison.Ordinal) && string.CompareOrdinal(resource[prefix.Length..], script) < 0;
    }

    /// <summary>
    /// Applies the scripts as an earlier database applied them: before 0425 (TASK-CORE-089) the Demo scripts wrote with
    /// ON CONFLICT on the one-column keys, so the company_id that the approved exception added is taken out again.
    /// </summary>
    private void Deploy(string journal, Func<string, bool> filter)
    {
        var assembly = typeof(DatabaseMigrator).Assembly;
        var scripts = assembly.GetManifestResourceNames().Where(filter).Order(StringComparer.Ordinal).Select(name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return new SqlScript(name, reader.ReadToEnd().Replace("ON CONFLICT (company_id, ", "ON CONFLICT (", StringComparison.Ordinal));
        });
        var result = DeployChanges.To
            .PostgresqlDatabase(_connectionString)
            .JournalToPostgresqlTable(_schema, journal)
            .WithTransactionPerScript()
            .WithScripts(scripts)
            .LogTo(new NoOpUpgradeLog())
            .Build()
            .PerformUpgrade();
        result.Successful.Should().BeTrue(result.Error?.Message);
    }

    private NpgsqlConnection Open()
    {
        var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private List<string> Rows(string sql)
    {
        using var connection = Open();
        using var command = new NpgsqlCommand(sql, connection);
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(reader.GetString(0));
        }
        return rows;
    }

    // Table names come from the catalog, not from input
    private static long Scalar(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    // The schema is the t_<guid> this class made (not outside input)
    private static void Execute(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
