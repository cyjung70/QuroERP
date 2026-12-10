using System.Data;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.FieldPolicies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.FieldPolicies;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.Tax;

/// <summary>
/// A US company and a KR company in one database: each keeps its own base currency, tax calculation mode, module decimals, tax
/// codes, tax areas, exchange rates, field policies and default business place, and neither reads or changes the other's rows
/// (TASK-CORE-094, localization.md, tax.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class LocalizationTaxCompanyIsolationTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly DateOnly Day = new(2026, 11, 2);

    [DatabaseFact, Trait("Id", "CORE-094-IT-01"), Trait("Rule", "BC-BR-312"), Trait("Rule", "BC-BR-313")]
    public async Task EachCompany_HasItsOwnCountryBaseCurrencyTaxModeAndDecimals()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var localization = db.Get<ILocalizationRepository>();

        (await localization.FindCompanyAsync(us, tx, None)).Should().Be(
            new CompanyLocalizationRow("US", "USD", "en", TaxCalcMode.Document, "America/New_York"));
        (await localization.FindCompanyAsync(kr, tx, None)).Should().Be(
            new CompanyLocalizationRow("KR", "KRW", "ko", TaxCalcMode.Line, "Asia/Seoul"));
        (await localization.FindDecimalSettingsAsync(kr, tx, None)).Should().Equal(new DecimalSettingRow("MM", 3, "DOWN"));
        (await localization.FindDecimalSettingsAsync(us, tx, None)).Should().NotContain(new DecimalSettingRow("MM", 3, "DOWN"));
        (await localization.FindBaseCurrencyCodesAsync(tx, None)).Should().Contain(["KRW", "USD"]);

        var company = await db.Get<ICompanyRepository>().FindAsync(false, kr, tx, None);
        company!.CompanyCode.Should().Be("ISO-KR");
        company.BaseCurrencyCode.Should().Be("KRW");
    }

    [DatabaseFact, Trait("Id", "CORE-094-IT-02"), Trait("Rule", "BC-BR-503"), Trait("Rule", "BC-BR-513")]
    public async Task BothCompanies_UseTheSameTaxCode_AndEachCalculatesWithItsOwnRate()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var areas = db.Get<ITaxAreaRepository>();
        var codes = db.Get<ITaxCodeRepository>();
        var taxes = db.Get<ITaxRepository>();

        var usArea = await areas.InsertAsync(new TaxAreaFields("ISO-NY", "New York", "NY", []), "t", us, tx, None);
        await areas.SaveRatesAsync(usArea, new TaxAreaFields("ISO-NY", "New York", "NY", [new(new DateOnly(2026, 1, 1), 8.875m)]), "t", us, tx, None);
        var krArea = await areas.InsertAsync(new TaxAreaFields("ISO-NY", "Seoul", "NY", []), "t", kr, tx, None);
        var usCode = await codes.InsertAsync("ISO-TAX", new(TaxKind.SalesTax, 0m, usArea, false, true, Names()), "t", us, tx, None);
        var krCode = await codes.InsertAsync("ISO-TAX", new(TaxKind.VatStandard, 10m, null, true, true, Names()), "t", kr, tx, None);

        var usRow = (await taxes.FindTaxCodesAsync([usCode, krCode], us, tx, None)).Single();
        var krRow = (await taxes.FindTaxCodesAsync([usCode, krCode], kr, tx, None)).Single();
        var usRate = await new TaxAreaRateProvider(taxes, new FixedCompany(us)).GetRateAsync(usRow, Day, tx, None);
        var krRate = await new TaxAreaRateProvider(taxes, new FixedCompany(kr)).GetRateAsync(krRow, Day, tx, None);

        usRow.Id.Should().Be(usCode);
        krRow.Id.Should().Be(krCode);
        usRate.Should().Be(new TaxCodeRate(usCode, 8.875m, false));
        krRate.Should().Be(new TaxCodeRate(krCode, 10m, true));
        (await taxes.FindTaxAreaRatesAsync(usArea, kr, tx, None)).Should().BeEmpty();
        (await areas.FindIdByCodeAsync("ISO-NY", us, tx, None)).Should().Be(usArea);
        (await areas.FindIdByCodeAsync("ISO-NY", kr, tx, None)).Should().Be(krArea);
        (await codes.FindAllAsync(false, kr, tx, None)).Select(c => c.Id).Should().Equal(krCode);
        (await codes.FindTaxAreasAsync([usArea, krArea], kr, tx, None)).Should().Equal(krArea);
    }

    [DatabaseFact, Trait("Id", "CORE-094-IT-03")]
    public async Task OneCompany_CannotReadChangeOrDeleteTheOthersRows()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var rates = db.Get<IExchangeRateRepository>();
        var codes = db.Get<ITaxCodeRepository>();
        var areas = db.Get<ITaxAreaRepository>();
        var places = db.Get<IBusinessPlaceRepository>();
        var policies = db.Get<IFieldPolicyRepository>();
        var rateId = await rates.InsertAsync(new(Day, "EUR", 1.1m), "t", us, tx, None);
        var rate = (await rates.FindByIdsAsync([rateId], us, tx, None)).Single();
        var code = await codes.InsertAsync("ISO-TAX", new(TaxKind.None, 0m, null, false, true, Names()), "t", us, tx, None);
        var codeRow = (await codes.FindAllAsync(false, us, tx, None)).Single(c => c.Id == code);
        var area = await areas.InsertAsync(new TaxAreaFields("ISO-NY", "New York", "NY", []), "t", us, tx, None);
        var usPlace = (await places.FindDefaultIdAsync(us, tx, None))!.Value;
        var place = (await places.FindAsync(usPlace, false, us, tx, None))!;
        await policies.UpsertAsync("vendor.taxId", new FieldPolicyEntry("REQUIRED", null, null), "t", us, tx, None);

        (await rates.FindByIdsAsync([rateId], kr, tx, None)).Should().BeEmpty();
        (await rates.FindAsync(Day, Day, null, kr, tx, None)).Should().BeEmpty();
        (await rates.FindLatestAsync("EUR", Day, kr, tx, None)).Should().BeNull();
        (await rates.UpdateAsync(rateId, new(Day, "EUR", 2m), rate.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        await rates.DeleteAsync([rateId], kr, tx, None);
        (await codes.UpdateAsync(code, "ISO-TAX", new(TaxKind.None, 1m, null, false, true, Names()), codeRow.UpdatedAt, "t", kr, tx, None))
            .Should().BeFalse();
        await codes.DeleteAsync([code], kr, tx, None);
        (await areas.FindAsync(area, false, kr, tx, None)).Should().BeNull();
        (await areas.IsUsedByTaxCodesAsync(area, kr, tx, None)).Should().BeFalse();
        (await places.FindAsync(usPlace, false, kr, tx, None)).Should().BeNull();
        (await places.ListAsync(kr, tx, None)).Select(p => p.BusinessPlaceCode).Should().Equal("ISO-KR-BP");
        (await places.UpdateAsync(usPlace, Fields("Other"), place.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await policies.FindAllAsync(kr, tx, None)).Should().BeEmpty();
        await policies.DeleteAsync(["vendor.taxId"], kr, tx, None);

        (await rates.FindLatestAsync("EUR", Day, us, tx, None)).Should().Be(1.1m);
        (await codes.FindAllAsync(false, us, tx, None)).Should().Contain(c => c.Id == code && c.Rate == 0m);
        (await places.FindAsync(usPlace, false, us, tx, None))!.BusinessPlaceName.Should().Be(place.BusinessPlaceName);
        (await policies.FindAllAsync(us, tx, None)).Should().Contain(p => p.FieldKey == "vendor.taxId");
    }

    [DatabaseFact, Trait("Id", "CORE-094-IT-04"), Trait("Rule", "BC-BR-313")]
    public async Task OnlyTheCompanysOwnTransactions_LockItsCountry()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var companies = db.Get<ICompanyRepository>();
        var krBefore = await companies.HasTransactionsAsync(kr, tx, None);

        await db.Get<IExchangeRateRepository>().InsertAsync(new(Day, "EUR", 1.1m), "t", us, tx, None);

        krBefore.Should().BeFalse();
        (await companies.HasTransactionsAsync(us, tx, None)).Should().BeTrue();
        (await companies.HasTransactionsAsync(kr, tx, None)).Should().BeFalse();
        (await companies.HasUnbilledShipmentsAsync(kr, tx, None)).Should().BeFalse();
    }

    [DatabaseFact, Trait("Id", "CORE-094-IT-05"), Trait("Rule", "BC-BR-403")]
    public async Task ALanguageSwitchedOff_MovesTheUsersOfEachCompanyToItsOwnDefaultLanguage()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        await tx.Connection!.ExecuteAsync(
            """
            UPDATE sys_language SET use_yn = true WHERE lang_code = 'sw';
            INSERT INTO sys_app_user (company_id, userid, password_hash, lang_code, created_by, updated_by)
            VALUES (@us, 'iso-us', 'x', 'sw', 't', 't'), (@kr, 'iso-kr', 'x', 'sw', 't', 't');
            """,
            new { us, kr },
            tx);

        var moved = await db.Get<ILocalizationSettingRepository>().MoveUserLanguagesAsync(["sw"], "admin", tx, None);

        moved.Should().Be(2);
        (await tx.Connection!.QueryAsync<(string UserId, string LangCode)>(
                "SELECT userid, lang_code FROM sys_app_user WHERE userid LIKE 'iso-%' ORDER BY userid", transaction: tx))
            .Should().Equal(("iso-kr", "ko"), ("iso-us", "en"));
        (await db.Get<ILocalizationSettingRepository>().FindDefaultLangCodesAsync(tx, None)).Should().Contain(["en", "ko"]);
    }

    [DatabaseFact, Trait("Id", "CORE-094-IT-06"), Trait("Rule", "BC-BR-425"), Trait("Rule", "BC-BR-429")]
    public async Task DocumentCurrencies_AreTheCompanysOwn_OrEveryCompanysForTheSharedCountryDecimals()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var settings = db.Get<ILocalizationSettingRepository>();
        var before = await settings.FindDocumentCurrenciesAsync(DecimalModule.Mm, allCompanies: true, us, tx, None);
        // A KR goods issue line has no currency: for the US company it stands for the KR company's base currency
        await tx.Connection!.ExecuteAsync(
            """
            WITH g AS (
                INSERT INTO mm_goods_issue (company_id, gi_no, created_by, updated_by) VALUES (@kr, 'ISO-GI', 't', 't') RETURNING id)
            INSERT INTO mm_goods_issue_line (company_id, goods_issue_id, seq, created_by, updated_by)
            SELECT @kr, id, 1, 't', 't' FROM g;
            """,
            new { kr },
            tx);

        var usOwn = await settings.FindDocumentCurrenciesAsync(DecimalModule.Mm, allCompanies: false, us, tx, None);
        var usAll = await settings.FindDocumentCurrenciesAsync(DecimalModule.Mm, allCompanies: true, us, tx, None);
        var krOwn = await settings.FindDocumentCurrenciesAsync(DecimalModule.Mm, allCompanies: false, kr, tx, None);

        usOwn.Should().BeEquivalentTo(before.Where(c => c is not null && c != "KRW").Concat(before.Where(c => c is null)));
        usAll.Should().Contain("KRW");
        krOwn.Should().Equal([null]);
    }

    [DatabaseFact, Trait("Id", "CORE-094-IT-07"), Trait("Rule", "BC-BR-319")]
    public async Task ATaxCodeOrSecondDefaultBusinessPlaceTwiceInOneCompany_IsStillRefused()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (_, kr) = await TwoCompaniesAsync(tx);
        await db.Get<ITaxCodeRepository>().InsertAsync("ISO-TAX", new(TaxKind.None, 0m, null, false, true, Names()), "t", kr, tx, None);

        var code = () => db.Get<ITaxCodeRepository>().InsertAsync("ISO-TAX", new(TaxKind.None, 0m, null, false, true, Names()), "t", kr, tx, None);
        (await code.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("uq_bc_tax_code_company_id_tax_code");
    }

    /// <summary>
    /// Company US is the first company of the schema with its seed rows, set to US; company KR is new, with LINE tax calculation, its
    /// own MM decimals and a default business place.
    /// </summary>
    private async Task<(long Us, long Kr)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var connection = tx.Connection!;
        var us = db.Company.CompanyId;
        await connection.ExecuteAsync(
            """
            UPDATE bc_company
            SET country_code = 'US', base_currency_code = 'USD', default_lang_code = 'en', tax_calc_mode = 'DOCUMENT',
                time_zone = 'America/New_York'
            WHERE id = @us
            """,
            new { us },
            tx);
        var kr = await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ISO-KR', 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        await connection.ExecuteAsync(
            """
            INSERT INTO sys_decimal_setting (company_id, module, qty_decimals, rounding_mode, created_by, updated_by)
            VALUES (@kr, 'MM', 3, 'DOWN', 't', 't');
            INSERT INTO bc_business_place (company_id, business_place_code, business_place_name, is_default, created_by, updated_by)
            VALUES (@kr, 'ISO-KR-BP', 'Seoul', true, 't', 't');
            """,
            new { kr },
            tx);
        return (us, kr);
    }

    private static Dictionary<string, string?> Names() => new() { ["en"] = "Isolation" };

    private static Domain.Bc.BusinessPlaces.BusinessPlaceFields Fields(string name) =>
        new(name, null, null, null, null, null, null, null, null, null, null, null, true);

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }
}
