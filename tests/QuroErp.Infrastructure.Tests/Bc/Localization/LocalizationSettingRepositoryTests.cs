using Dapper;
using FluentAssertions;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common.Persistence;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Localization;

/// <summary>Localization setting writes (BC-UC-027) on real PostgreSQL. Each test rolls back.</summary>
[Collection(AuthSchemaDefinition.Name)]
public class LocalizationSettingRepositoryTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    [DatabaseFact, Trait("Id", "BC-UC-027-IT-01")]
    public async Task GetVersion_IsLatestUpdatedAtOfSettingRows_WithAndWithoutLock()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<ILocalizationSettingRepository>();
        await uow.Transaction.Connection!.ExecuteAsync(
            "UPDATE sys_decimal_setting SET updated_at = '2099-01-01T00:00:00Z' WHERE module = 'SD'", transaction: uow.Transaction);

        var version = await repository.GetVersionAsync(forUpdate: false, db.Company.CompanyId, uow.Transaction, None);
        var locked = await repository.GetVersionAsync(forUpdate: true, db.Company.CompanyId, uow.Transaction, None);

        version.Should().Be(new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero));
        locked.Should().Be(version);
    }

    [DatabaseFact, Trait("Id", "BC-UC-027-IT-02"), Trait("Rule", "BC-BR-425")]
    public async Task FindDocumentCurrencies_ReturnsTheCurrenciesOfDocumentsWithLines_PerModule()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<ILocalizationSettingRepository>();
        var before = await repository.FindDocumentCurrenciesAsync("MM", false, db.Company.CompanyId, uow.Transaction, None);
        // The KRW order has no lines, so it does not count
        await uow.Transaction.Connection!.ExecuteAsync(
            """
            WITH po AS (
                INSERT INTO mm_purchase_order (company_id, po_no, currency_code, exchange_rate, business_place_id, created_by, updated_by)
                VALUES (@Company, 'PO-IT', 'USD', 1, (SELECT id FROM bc_business_place WHERE is_default), 's', 's') RETURNING id)
            INSERT INTO mm_purchase_order_line (company_id, purchase_order_id, seq, tax_code_id, created_by, updated_by)
            SELECT @Company, id, 1, (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), 's', 's' FROM po;
            INSERT INTO mm_purchase_order (company_id, po_no, currency_code, exchange_rate, business_place_id, created_by, updated_by)
            VALUES (@Company, 'PO-IT2', 'KRW', 1, (SELECT id FROM bc_business_place WHERE is_default), 's', 's');
            """,
            new { Company = db.Company.CompanyId },
            uow.Transaction);

        var mm = await repository.FindDocumentCurrenciesAsync("MM", false, db.Company.CompanyId, uow.Transaction, None);
        var sd = await repository.FindDocumentCurrenciesAsync("SD", false, db.Company.CompanyId, uow.Transaction, None);

        before.Should().BeEmpty();
        mm.Should().Equal("USD");
        sd.Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "BC-UT-425"), Trait("Rule", "BC-BR-425"), Trait("Rule", "BC-BR-429")]
    public async Task FindDocumentCurrencies_CountsSalesOrdersWithLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<ILocalizationSettingRepository>();
        // The USD order has no lines, so it does not count
        await uow.Transaction.Connection!.ExecuteAsync(
            """
            WITH so AS (
                INSERT INTO sd_sales_order (company_id, so_no, currency_code, exchange_rate, business_place_id, created_by, updated_by)
                VALUES (@Company, 'SO-IT', 'KRW', 1, (SELECT id FROM bc_business_place WHERE is_default), 's', 's') RETURNING id)
            INSERT INTO sd_sales_order_line (company_id, sales_order_id, seq, tax_code_id, created_by, updated_by)
            SELECT @Company, id, 1, (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), 's', 's' FROM so;
            INSERT INTO sd_sales_order (company_id, so_no, currency_code, exchange_rate, business_place_id, created_by, updated_by)
            VALUES (@Company, 'SO-IT2', 'USD', 1, (SELECT id FROM bc_business_place WHERE is_default), 's', 's');
            """,
            new { Company = db.Company.CompanyId },
            uow.Transaction);

        var sd = await repository.FindDocumentCurrenciesAsync("SD", false, db.Company.CompanyId, uow.Transaction, None);

        sd.Should().Equal("KRW");
    }

    // TASK-SD-067: quotation lines are document lines in their quotation's currency
    [DatabaseFact, Trait("Id", "BC-UT-425"), Trait("Rule", "BC-BR-425"), Trait("Rule", "BC-BR-429")]
    public async Task FindDocumentCurrencies_CountsQuotationsWithLines()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<ILocalizationSettingRepository>();
        // The EUR quotation has no lines, so it does not count
        await uow.Transaction.Connection!.ExecuteAsync(
            """
            WITH c AS (INSERT INTO bc_customer (company_id, c_name, created_by, updated_by) VALUES (@Company, 'QT-IT', 's', 's') RETURNING id),
                 i AS (INSERT INTO bc_item (company_id, item_cd, created_by, updated_by) VALUES (@Company, 'QT-IT', 's', 's') RETURNING id),
                 q AS (INSERT INTO sd_quotation (company_id, quotation_no, customer_id, business_place_id, quotation_dt, valid_to, currency_code,
                                                 exchange_rate, created_by, updated_by)
                       SELECT @Company, 'QT-IT', c.id, (SELECT id FROM bc_business_place WHERE is_default), '2026-11-05', '2026-12-05', 'KRW', 1,
                              's', 's' FROM c RETURNING id, customer_id),
                 e AS (INSERT INTO sd_quotation (company_id, quotation_no, customer_id, business_place_id, quotation_dt, valid_to, currency_code,
                                                 exchange_rate, created_by, updated_by)
                       SELECT @Company, 'QT-IT2', c.id, (SELECT id FROM bc_business_place WHERE is_default), '2026-11-05', '2026-12-05', 'EUR', 1,
                              's', 's' FROM c RETURNING id)
            INSERT INTO sd_quotation_line (company_id, quotation_id, seq, item_id, qty, prc, tax_code_id, created_by, updated_by)
            SELECT @Company, q.id, 1, i.id, 1, 1, (SELECT id FROM bc_tax_code WHERE tax_code = 'NONE'), 's', 's' FROM q, i, e;
            """,
            new { Company = db.Company.CompanyId },
            uow.Transaction);

        var sd = await repository.FindDocumentCurrenciesAsync("SD", false, db.Company.CompanyId, uow.Transaction, None);

        sd.Should().Equal("KRW");
    }

    [DatabaseFact, Trait("Id", "BC-UC-027-IT-03")]
    public async Task Updates_ChangeOnlyRowsWithNewValues()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        // The fixture has a first company (TASK-CORE-091); this test starts before it, and the rollback brings it back
        await uow.Transaction.Connection!.ExecuteAsync(TestDatabase.RemoveCompaniesSql, transaction: uow.Transaction);
        var repository = db.Get<ILocalizationSettingRepository>();
        var localization = db.Get<ILocalizationRepository>();
        var connection = uow.Transaction.Connection!;
        await connection.ExecuteAsync(
            """
            UPDATE sys_language SET updated_at = 'epoch', updated_by = 'old';
            UPDATE bc_country_decimal SET updated_at = 'epoch', updated_by = 'old';
            INSERT INTO bc_company (id, company_code, name, country_code, base_currency_code, default_lang_code, time_zone, created_by, updated_by)
            VALUES (@Company, 'MAIN', 'Quro', 'KR', 'KRW', 'ko', 'Asia/Seoul', 's', 'old');
            UPDATE sys_decimal_setting SET company_id = @Company, updated_at = 'epoch', updated_by = 'old';
            """,
            new { Company = db.Company.CompanyId },
            uow.Transaction);

        await repository.UpdateLanguagesAsync([new("en", true), new("sw", true)], "admin", uow.Transaction, None);
        await repository.UpdateCountryDecimalsAsync([new("US", "SD", 2), new("KR", "SD", 1)], "admin", uow.Transaction, None);
        await repository.UpdateDecimalSettingsAsync([new("MM", 2, "HALF_UP"), new("SD", 0, "DOWN")], "admin", db.Company.CompanyId, uow.Transaction, None);
        await repository.UpdateTaxCalcModeAsync("LINE", "admin", db.Company.CompanyId, uow.Transaction, None);

        var changed = (await connection.QueryAsync<string>(
            """
            SELECT 'lang ' || lang_code FROM sys_language WHERE updated_by = 'admin'
            UNION ALL SELECT 'country ' || country_code || ' ' || module FROM bc_country_decimal WHERE updated_by = 'admin'
            UNION ALL SELECT 'module ' || module FROM sys_decimal_setting WHERE updated_by = 'admin'
            UNION ALL SELECT 'company' FROM bc_company WHERE updated_by = 'admin'
            ORDER BY 1
            """,
            transaction: uow.Transaction)).ToList();
        changed.Should().Equal("company", "country KR SD", "lang sw", "module SD");
        (await localization.FindCompanyAsync(db.Company.CompanyId, uow.Transaction, None))!.TaxCalcMode.Should().Be("LINE");
        (await localization.FindCountryDecimalsAsync(uow.Transaction, None)).Should().Contain(new CountryDecimalRow("KR", "SD", 1));
        (await localization.FindDecimalSettingsAsync(db.Company.CompanyId, uow.Transaction, None)).Should().Contain(new DecimalSettingRow("SD", 0, "DOWN"));
        (await repository.GetVersionAsync(forUpdate: false, db.Company.CompanyId, uow.Transaction, None)).Should().BeAfter(DateTimeOffset.UnixEpoch);
    }

    [DatabaseFact, Trait("Id", "BC-UC-027-IT-05"), Trait("Rule", "BC-BR-439")]
    public async Task UpdateCompanyDefaults_SavesTheFourValues_AndSkipsAnUnchangedRow()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        await uow.Transaction.Connection!.ExecuteAsync(TestDatabase.RemoveCompaniesSql, transaction: uow.Transaction);
        var repository = db.Get<ILocalizationSettingRepository>();
        var localization = db.Get<ILocalizationRepository>();
        var connection = uow.Transaction.Connection!;
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_company (id, company_code, name, country_code, base_currency_code, default_lang_code, time_zone, date_format,
                                    created_by, updated_by)
            VALUES (@Company, 'MAIN', 'Quro', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'yyyy-MM-dd', 's', 'old');
            """,
            new { Company = db.Company.CompanyId },
            uow.Transaction);
        var stored = (await localization.FindCompanyAsync(db.Company.CompanyId, uow.Transaction, None))!;

        await repository.UpdateCompanyDefaultsAsync(
            new CompanyDefaultsRow("ko", "Asia/Seoul", "yyyy-MM-dd", false), "same", db.Company.CompanyId, uow.Transaction, None);
        var unchangedBy = await connection.ExecuteScalarAsync<string>(
            "SELECT updated_by FROM bc_company WHERE id = @Company", new { Company = db.Company.CompanyId }, uow.Transaction);
        await repository.UpdateCompanyDefaultsAsync(
            new CompanyDefaultsRow("en", "America/New_York", "dd/MM/yyyy", true), "admin", db.Company.CompanyId, uow.Transaction, None);
        var saved = (await localization.FindCompanyAsync(db.Company.CompanyId, uow.Transaction, None))!;

        (stored.DateFormat, stored.TaxIncludedDefault).Should().Be(("yyyy-MM-dd", false));
        unchangedBy.Should().Be("old");
        (saved.DefaultLangCode, saved.TimeZone, saved.DateFormat, saved.TaxIncludedDefault)
            .Should().Be(("en", "America/New_York", "dd/MM/yyyy", true));
    }

    [DatabaseFact, Trait("Id", "BC-UT-438"), Trait("Rule", "BC-BR-438")]
    public async Task DateFormat_OutsideTheThreeFormats_IsRefusedByTheTable()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);

        var act = () => uow.Transaction.Connection!.ExecuteAsync(
            "UPDATE bc_company SET date_format = 'yyyy/MM/dd' WHERE id = @Company", new { Company = db.Company.CompanyId }, uow.Transaction);

        await act.Should().ThrowAsync<Npgsql.PostgresException>().Where(e => e.ConstraintName == "ck_bc_company_date_format");
    }

    [DatabaseFact, Trait("Id", "BC-UC-027-IT-04")]
    public async Task MoveUserLanguages_MovesOnlyUsersOfThoseLanguages()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var repository = db.Get<ILocalizationSettingRepository>();
        var connection = uow.Transaction.Connection!;
        await connection.ExecuteAsync(
            """
            UPDATE sys_language SET use_yn = true WHERE lang_code = 'sw';
            UPDATE bc_company SET default_lang_code = 'en' WHERE id = @Company;
            INSERT INTO sys_app_user (company_id, userid, password_hash, lang_code, created_by, updated_by)
            VALUES (@Company, 'it-ko', 'x', 'ko', 's', 's'), (@Company, 'it-sw', 'x', 'sw', 's', 's'), (@Company, 'it-en', 'x', 'en', 's', 's'),
                   (@Company, 'it-none', 'x', NULL, 's', 's');
            """,
            new { Company = db.Company.CompanyId },
            uow.Transaction);

        var moved = await repository.MoveUserLanguagesAsync(["ko", "sw"], "admin", uow.Transaction, None);

        moved.Should().Be(2);
        var users = (await connection.QueryAsync<(string UserId, string? LangCode, string UpdatedBy)>(
            "SELECT userid, lang_code, updated_by FROM sys_app_user WHERE userid LIKE 'it-%' ORDER BY userid", transaction: uow.Transaction)).ToList();
        users.Should().Equal(("it-en", "en", "s"), ("it-ko", "en", "admin"), ("it-none", null, "s"), ("it-sw", "en", "admin"));
    }
}
