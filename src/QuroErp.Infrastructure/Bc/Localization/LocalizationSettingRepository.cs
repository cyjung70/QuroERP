using System.Data;
using Dapper;
using QuroErp.Application.Bc.Localization;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Localization;

internal sealed class LocalizationSettingRepository : ILocalizationSettingRepository
{
    // Shared languages and country decimals, and the signed-in company's decimal settings and row (TASK-CORE-094).
    // GREATEST skips NULL (no such company)
    private const string SelectVersion = """
        SELECT GREATEST(
            (SELECT max(updated_at) FROM sys_language),
            (SELECT max(updated_at) FROM bc_country_decimal),
            (SELECT max(updated_at) FROM sys_decimal_setting WHERE company_id = @CompanyId),
            (SELECT updated_at FROM bc_company WHERE id = @CompanyId))
        """;

    private const string SelectVersionForUpdate = """
        SELECT GREATEST(
            (SELECT max(updated_at) FROM (SELECT updated_at FROM sys_language FOR UPDATE) l),
            (SELECT max(updated_at) FROM (SELECT updated_at FROM bc_country_decimal FOR UPDATE) c),
            (SELECT max(updated_at) FROM (SELECT updated_at FROM sys_decimal_setting WHERE company_id = @CompanyId FOR UPDATE) d),
            (SELECT updated_at FROM (SELECT updated_at FROM bc_company WHERE id = @CompanyId FOR UPDATE) b))
        """;

    // Document lines of each module and their document currency (BC-BR-425, BC-BR-429). Quotation lines count with their quotation's
    // currency (TASK-SD-067); the shipment issues stock and the sales invoice bills it, and the supplier invoice bills the goods
    // receipt. Lines of documents without a
    // currency answer NULL. sd_production_result_line is the SD simple result for sales BOM (SET) items, not a production (PP) document.
    // Each row carries its company (TASK-CORE-094): Scoped keeps the signed-in company's rows, or every company's rows when
    // @AllCompanies; a line of another company without a currency answers that company's base currency, whose country row it uses.
    private const string MmCurrencies = """
        SELECT h.company_id, h.currency_code FROM mm_purchase_order h
        WHERE EXISTS (SELECT 1 FROM mm_purchase_order_line l WHERE l.purchase_order_id = h.id)
        UNION
        SELECT h.company_id, h.currency_code FROM mm_goods_receipt h
        WHERE EXISTS (SELECT 1 FROM mm_goods_receipt_line l WHERE l.goods_receipt_id = h.id)
        UNION
        SELECT h.company_id, h.currency_code FROM mm_supplier_invoice h
        WHERE EXISTS (SELECT 1 FROM mm_supplier_invoice_line l WHERE l.supplier_invoice_id = h.id)
        UNION
        SELECT c.id, NULL FROM bc_company c
        WHERE EXISTS (SELECT 1 FROM mm_goods_issue_line l WHERE l.company_id = c.id)
            OR EXISTS (SELECT 1 FROM mm_goods_return_line l WHERE l.company_id = c.id)
            OR EXISTS (SELECT 1 FROM mm_unplanned_receipt_line l WHERE l.company_id = c.id)
            OR EXISTS (SELECT 1 FROM mm_stock_count_line l WHERE l.company_id = c.id)
            OR EXISTS (SELECT 1 FROM mm_stock_transfer_line l WHERE l.company_id = c.id)
        """;

    private const string SdCurrencies = """
        SELECT h.company_id, h.currency_code FROM sd_sales_order h
        WHERE EXISTS (SELECT 1 FROM sd_sales_order_line l WHERE l.sales_order_id = h.id)
        UNION
        SELECT h.company_id, h.currency_code FROM sd_quotation h WHERE EXISTS (SELECT 1 FROM sd_quotation_line l WHERE l.quotation_id = h.id)
        UNION
        SELECT h.company_id, h.currency_code FROM sd_shipment h WHERE EXISTS (SELECT 1 FROM sd_shipment_line l WHERE l.shipment_id = h.id)
        UNION
        SELECT h.company_id, h.currency_code FROM sd_sales_invoice h
        WHERE EXISTS (SELECT 1 FROM sd_sales_invoice_line l WHERE l.sales_invoice_id = h.id)
        UNION
        SELECT c.id, NULL FROM bc_company c WHERE EXISTS (SELECT 1 FROM sd_production_result_line l WHERE l.company_id = c.id)
        """;

    private const string ScopedHead = """
        SELECT DISTINCT CASE WHEN d.company_id = @CompanyId THEN d.currency_code ELSE coalesce(d.currency_code, c.base_currency_code) END
        FROM (
        """;

    private const string ScopedTail = """
        ) d
        JOIN bc_company c ON c.id = d.company_id
        WHERE @AllCompanies OR d.company_id = @CompanyId
        """;

    private const string SelectMmCurrencies = ScopedHead + MmCurrencies + ScopedTail;

    private const string SelectSdCurrencies = ScopedHead + SdCurrencies + ScopedTail;

    private const string UpdateLanguage = """
        UPDATE sys_language
        SET use_yn = @UseYn, updated_at = now(), updated_by = @UpdatedBy
        WHERE lang_code = @LangCode AND use_yn <> @UseYn
        """;

    private const string UpdateCountryDecimal = """
        UPDATE bc_country_decimal
        SET unit_price_decimals = @UnitPriceDecimals, updated_at = now(), updated_by = @UpdatedBy
        WHERE country_code = @CountryCode AND module = @Module AND unit_price_decimals <> @UnitPriceDecimals
        """;

    private const string UpdateDecimalSetting = """
        UPDATE sys_decimal_setting
        SET qty_decimals = @QtyDecimals, rounding_mode = @RoundingMode, updated_at = now(), updated_by = @UpdatedBy
        WHERE company_id = @CompanyId AND module = @Module AND (qty_decimals <> @QtyDecimals OR rounding_mode <> @RoundingMode)
        """;

    private const string UpdateTaxCalcMode = """
        UPDATE bc_company
        SET tax_calc_mode = @TaxCalcMode, updated_at = now(), updated_by = @UpdatedBy
        WHERE id = @CompanyId AND tax_calc_mode <> @TaxCalcMode
        """;

    private const string UpdateCompanyDefaults = """
        UPDATE bc_company
        SET default_lang_code = @DefaultLangCode, time_zone = @TimeZone, date_format = @DateFormat,
            tax_included_default = @TaxIncludedDefault, updated_at = now(), updated_by = @UpdatedBy
        WHERE id = @CompanyId
          AND (default_lang_code <> @DefaultLangCode OR time_zone <> @TimeZone OR date_format <> @DateFormat
               OR tax_included_default <> @TaxIncludedDefault)
        """;

    // Languages are shared (TASK-CORE-094): users of every company move to their own company's default language
    private const string UpdateUserLanguages = """
        UPDATE sys_app_user u
        SET lang_code = c.default_lang_code, updated_at = now(), updated_by = @UpdatedBy
        FROM bc_company c
        WHERE u.company_id = c.id AND u.lang_code = ANY(@FromLangCodes)
        """;

    private const string SelectDefaultLangCodes = "SELECT DISTINCT default_lang_code FROM bc_company ORDER BY default_lang_code";

    public async Task<DateTimeOffset> GetVersionAsync(
        bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        // Npgsql reads timestamptz as a UTC DateTime
        var version = await transaction.Connection!.ExecuteScalarAsync<DateTime?>(CompanySql.Command(
            forUpdate ? SelectVersionForUpdate : SelectVersion, companyId, null, transaction, cancellationToken));
        return version is { } value ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc)) : DateTimeOffset.UnixEpoch;
    }

    public async Task<IReadOnlyList<string?>> FindDocumentCurrenciesAsync(
        string moduleCode, bool allCompanies, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var sql = moduleCode switch
        {
            "MM" => SelectMmCurrencies,
            "SD" => SelectSdCurrencies,
            _ => throw new ArgumentOutOfRangeException(nameof(moduleCode), moduleCode, "Only MM and SD have decimal settings."),
        };
        return (await transaction.Connection!.QueryAsync<string?>(
            CompanySql.Command(sql, companyId, new { AllCompanies = allCompanies }, transaction, cancellationToken))).AsList();
    }

    public Task UpdateLanguagesAsync(
        IReadOnlyList<LanguageUseRow> languages, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            UpdateLanguage,
            languages.Select(l => new { l.LangCode, l.UseYn, UpdatedBy = updatedBy }).ToList(),
            transaction,
            cancellationToken: cancellationToken));

    public Task UpdateCountryDecimalsAsync(
        IReadOnlyList<CountryDecimalRow> countryDecimals, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            UpdateCountryDecimal,
            countryDecimals.Select(d => new { d.CountryCode, d.Module, d.UnitPriceDecimals, UpdatedBy = updatedBy }).ToList(),
            transaction,
            cancellationToken: cancellationToken));

    public Task UpdateDecimalSettingsAsync(
        IReadOnlyList<DecimalSettingRow> settings, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            UpdateDecimalSetting,
            settings.Select(s => new { CompanyId = companyId, s.Module, s.QtyDecimals, s.RoundingMode, UpdatedBy = updatedBy }).ToList(),
            transaction,
            cancellationToken: cancellationToken));

    public Task UpdateTaxCalcModeAsync(
        string taxCalcMode, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateTaxCalcMode, companyId, new { TaxCalcMode = taxCalcMode, UpdatedBy = updatedBy }, transaction, cancellationToken));

    public Task UpdateCompanyDefaultsAsync(
        CompanyDefaultsRow defaults, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateCompanyDefaults,
            companyId,
            new { defaults.DefaultLangCode, defaults.TimeZone, defaults.DateFormat, defaults.TaxIncludedDefault, UpdatedBy = updatedBy },
            transaction,
            cancellationToken));

    public Task<int> MoveUserLanguagesAsync(
        IReadOnlyList<string> fromLangCodes, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(new CommandDefinition(
            UpdateUserLanguages,
            new { FromLangCodes = fromLangCodes.ToArray(), UpdatedBy = updatedBy },
            transaction,
            cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<string>> FindDefaultLangCodesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<string>(
            new CommandDefinition(SelectDefaultLangCodes, transaction: transaction, cancellationToken: cancellationToken))).AsList();
}
