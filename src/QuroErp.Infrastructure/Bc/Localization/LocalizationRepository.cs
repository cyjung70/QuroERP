using System.Data;
using Dapper;
using QuroErp.Application.Bc.Localization;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Localization;

internal sealed class LocalizationRepository : ILocalizationRepository
{
    // The signed-in company (TASK-CORE-094): country, base currency and tax calculation mode are per company
    private const string SelectCompany = """
        SELECT country_code, base_currency_code, default_lang_code, tax_calc_mode, time_zone, date_format, tax_included_default
        FROM bc_company
        WHERE id = @CompanyId
        """;

    // The business clock of a company (TASK-CORE-091); a request without a company yet uses the first one
    private const string SelectTimeZone = """
        SELECT time_zone FROM bc_company WHERE id = coalesce(@CompanyId, (SELECT min(id) FROM bc_company))
        """;

    // Every company's base currency (TASK-CORE-094): the currency master is shared
    private const string SelectBaseCurrencyCodes = "SELECT DISTINCT base_currency_code FROM bc_company ORDER BY base_currency_code";

    private const string SelectLanguages = """
        SELECT lang_code, sort_order, use_yn FROM sys_language ORDER BY sort_order, lang_code
        """;

    private const string SelectCurrencies = """
        SELECT id, currency_code, decimals, use_yn, country_code FROM bc_currency ORDER BY currency_code
        """;

    private const string SelectDecimalSettings = """
        SELECT module, qty_decimals, rounding_mode FROM sys_decimal_setting WHERE company_id = @CompanyId ORDER BY module
        """;

    private const string SelectCountryDecimals = """
        SELECT country_code, module, unit_price_decimals FROM bc_country_decimal ORDER BY country_code, module
        """;

    public Task<CompanyLocalizationRow?> FindCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<CompanyLocalizationRow>(
            CompanySql.Command(SelectCompany, companyId, null, transaction, cancellationToken));

    public Task<string?> FindTimeZoneAsync(long? companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            new CommandDefinition(SelectTimeZone, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<string>> FindBaseCurrencyCodesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<string>(
            new CommandDefinition(SelectBaseCurrencyCodes, transaction: transaction, cancellationToken: cancellationToken))).AsList();

    public async Task<IReadOnlyList<LanguageRow>> FindLanguagesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<LanguageRow>(
            new CommandDefinition(SelectLanguages, transaction: transaction, cancellationToken: cancellationToken))).AsList();

    public async Task<IReadOnlyList<CurrencyRow>> FindCurrenciesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CurrencyRow>(
            new CommandDefinition(SelectCurrencies, transaction: transaction, cancellationToken: cancellationToken))).AsList();

    public async Task<IReadOnlyList<DecimalSettingRow>> FindDecimalSettingsAsync(
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<DecimalSettingRow>(
            CompanySql.Command(SelectDecimalSettings, companyId, null, transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<CountryDecimalRow>> FindCountryDecimalsAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CountryDecimalRow>(
            new CommandDefinition(SelectCountryDecimals, transaction: transaction, cancellationToken: cancellationToken))).AsList();
}
