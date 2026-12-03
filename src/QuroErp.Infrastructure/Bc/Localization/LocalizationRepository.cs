using System.Data;
using Dapper;
using QuroErp.Application.Bc.Localization;

namespace QuroErp.Infrastructure.Bc.Localization;

internal sealed class LocalizationRepository : ILocalizationRepository
{
    // Single company (BC-BR-301): the lowest id is the company
    private const string SelectCompany = """
        SELECT country_code, base_currency_code, default_lang_code, tax_calc_mode, time_zone
        FROM bc_company
        ORDER BY id
        LIMIT 1
        """;

    // The business clock of a company (TASK-CORE-091); a request without a company yet uses the first one
    private const string SelectTimeZone = """
        SELECT time_zone FROM bc_company WHERE id = coalesce(@CompanyId, (SELECT min(id) FROM bc_company))
        """;

    private const string SelectLanguages = """
        SELECT lang_code, sort_order, use_yn FROM sys_language ORDER BY sort_order, lang_code
        """;

    private const string SelectCurrencies = """
        SELECT id, currency_code, decimals, use_yn, country_code FROM bc_currency ORDER BY currency_code
        """;

    private const string SelectDecimalSettings = """
        SELECT module, qty_decimals, rounding_mode FROM sys_decimal_setting ORDER BY module
        """;

    private const string SelectCountryDecimals = """
        SELECT country_code, module, unit_price_decimals FROM bc_country_decimal ORDER BY country_code, module
        """;

    public Task<CompanyLocalizationRow?> FindCompanyAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<CompanyLocalizationRow>(
            new CommandDefinition(SelectCompany, transaction: transaction, cancellationToken: cancellationToken));

    public Task<string?> FindTimeZoneAsync(long? companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            new CommandDefinition(SelectTimeZone, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public async Task<IReadOnlyList<LanguageRow>> FindLanguagesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<LanguageRow>(
            new CommandDefinition(SelectLanguages, transaction: transaction, cancellationToken: cancellationToken))).AsList();

    public async Task<IReadOnlyList<CurrencyRow>> FindCurrenciesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CurrencyRow>(
            new CommandDefinition(SelectCurrencies, transaction: transaction, cancellationToken: cancellationToken))).AsList();

    public async Task<IReadOnlyList<DecimalSettingRow>> FindDecimalSettingsAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<DecimalSettingRow>(
            new CommandDefinition(SelectDecimalSettings, transaction: transaction, cancellationToken: cancellationToken))).AsList();

    public async Task<IReadOnlyList<CountryDecimalRow>> FindCountryDecimalsAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CountryDecimalRow>(
            new CommandDefinition(SelectCountryDecimals, transaction: transaction, cancellationToken: cancellationToken))).AsList();
}
