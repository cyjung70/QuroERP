using System.Data;

namespace QuroErp.Application.Bc.Localization;

/// <summary>Requested use_yn of a language.</summary>
public sealed record LanguageUseRow(string LangCode, bool UseYn);

/// <summary>bc_company default_lang_code, time_zone, date_format and tax_included_default.</summary>
public sealed record CompanyDefaultsRow(string DefaultLangCode, string TimeZone, string DateFormat, bool TaxIncludedDefault);

/// <summary>
/// Writes of the localization setting screen (BC-UC-027): sys_language, bc_country_decimal, sys_decimal_setting and
/// bc_company.tax_calc_mode. Updates skip rows whose values do not change, so their updated_at stays.
/// </summary>
public interface ILocalizationSettingRepository
{
    /// <summary>
    /// Latest updated_at of sys_language, bc_country_decimal, and the company's sys_decimal_setting rows and bc_company row: the
    /// version PUT compares (TASK-CORE-094).
    /// </summary>
    /// <param name="forUpdate">Lock those rows until the transaction ends.</param>
    Task<DateTimeOffset> GetVersionAsync(bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The distinct document currencies of the module's (MM, SD) document lines of the company, or of every company when
    /// allCompanies (TASK-CORE-094); null for the company's lines of documents without a currency, and another company's base
    /// currency for that company's lines without one. Empty when there are no such document lines.
    /// </summary>
    Task<IReadOnlyList<string?>> FindDocumentCurrenciesAsync(
        string moduleCode, bool allCompanies, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task UpdateLanguagesAsync(IReadOnlyList<LanguageUseRow> languages, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken);

    Task UpdateCountryDecimalsAsync(
        IReadOnlyList<CountryDecimalRow> countryDecimals, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Updates the company's module settings (TASK-CORE-094).</summary>
    Task UpdateDecimalSettingsAsync(
        IReadOnlyList<DecimalSettingRow> settings, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Sets tax_calc_mode of the company (TASK-CORE-094).</summary>
    Task UpdateTaxCalcModeAsync(
        string taxCalcMode, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the company default language, time zone, date format and VAT included default (BC-BR-314, 318, 438, 550), which only the
    /// localization setting changes (BC-BR-439).
    /// </summary>
    Task UpdateCompanyDefaultsAsync(
        CompanyDefaultsRow defaults, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Moves users whose language is one of fromLangCodes to their own company's default language (BC-BR-403). Languages are
    /// shared, so this covers users of every company (TASK-CORE-094).
    /// </summary>
    /// <returns>Number of users moved.</returns>
    Task<int> MoveUserLanguagesAsync(
        IReadOnlyList<string> fromLangCodes, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The distinct default languages of every company: none of them may be switched off (BC-BR-403, TASK-CORE-094).</summary>
    Task<IReadOnlyList<string>> FindDefaultLangCodesAsync(IDbTransaction transaction, CancellationToken cancellationToken);
}
