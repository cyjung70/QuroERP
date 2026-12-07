using System.Data;

namespace QuroErp.Application.Bc.Localization;

/// <summary>Country values of the single company (bc_company, BC-BR-312~314, BC-BR-318, BC-BR-543).</summary>
/// <param name="TaxIncludedDefault">bc_company.tax_included_default: VAT included for new documents when no earlier document or partner decides (BC-BR-550).</param>
public sealed record CompanyLocalizationRow(
    string CountryCode, string BaseCurrencyCode, string DefaultLangCode, string TaxCalcMode, string TimeZone, bool TaxIncludedDefault = false);

/// <summary>sys_language row.</summary>
public sealed record LanguageRow(string LangCode, int SortOrder, bool UseYn);

/// <summary>bc_currency row. Id is the owner id of bc_currency_translation. CountryCode may be null (BC-BR-428).</summary>
public sealed record CurrencyRow(long Id, string CurrencyCode, int Decimals, bool UseYn, string? CountryCode);

/// <summary>sys_decimal_setting row.</summary>
public sealed record DecimalSettingRow(string Module, int QtyDecimals, string RoundingMode);

/// <summary>bc_country_decimal row.</summary>
public sealed record CountryDecimalRow(string CountryCode, string Module, int UnitPriceDecimals);

/// <summary>Localization settings (localization.md). Callers pass their own transaction.</summary>
public interface ILocalizationRepository
{
    /// <returns>The signed-in company (TASK-CORE-094), or null when it does not exist.</returns>
    Task<CompanyLocalizationRow?> FindCompanyAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>bc_company.time_zone of the company; the first company when companyId is null (TASK-CORE-091).</summary>
    /// <returns>Null when there is no such company.</returns>
    Task<string?> FindTimeZoneAsync(long? companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>All languages in sort_order.</summary>
    Task<IReadOnlyList<LanguageRow>> FindLanguagesAsync(IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The distinct base currencies of every company: none of them may be switched off (BC-BR-312, TASK-CORE-094).</summary>
    Task<IReadOnlyList<string>> FindBaseCurrencyCodesAsync(IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>All currencies in currency_code order.</summary>
    Task<IReadOnlyList<CurrencyRow>> FindCurrenciesAsync(IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>All module settings in module order.</summary>
    Task<IReadOnlyList<DecimalSettingRow>> FindDecimalSettingsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>All country unit price decimals in country_code, module order.</summary>
    Task<IReadOnlyList<CountryDecimalRow>> FindCountryDecimalsAsync(IDbTransaction transaction, CancellationToken cancellationToken);
}
