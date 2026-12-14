using QuroErp.Contracts.Bc.Localization;

namespace QuroErp.Web.Components.Pages.Bc.Models;

/// <summary>
/// The localization setting form (BC-UC-027). Country and base currency are read only (BC-BR-439); the API checks every value
/// (BC-BR-314, 318, 401~403, 422~425, 438, 543, 549, 550).
/// </summary>
public sealed class LocalizationSettingModel
{
    public string? CountryCode { get; set; }
    public string? BaseCurrencyCode { get; set; }
    public string? DefaultLangCode { get; set; }
    public string? TimeZone { get; set; }
    public string? DateFormat { get; set; }
    public string? TaxCalcMode { get; set; }
    public bool TaxIncludedDefault { get; set; }
    public List<LanguageUseModel> Languages { get; set; } = [];
    public List<CountryDecimalModel> CountryDecimals { get; set; } = [];
    public List<ModuleDecimalModel> DecimalSettings { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }

    public static LocalizationSettingModel From(LocalizationSettingDto dto) => new()
    {
        CountryCode = dto.CountryCode,
        BaseCurrencyCode = dto.BaseCurrencyCode,
        DefaultLangCode = dto.DefaultLangCode,
        TimeZone = dto.TimeZone,
        DateFormat = dto.DateFormat,
        TaxCalcMode = dto.TaxCalcMode,
        TaxIncludedDefault = dto.TaxIncludedDefault,
        Languages = [.. dto.Languages.Select(l => new LanguageUseModel { LangCode = l.LangCode, UseYn = l.UseYn })],
        CountryDecimals =
        [
            .. dto.CountryDecimals.Select(d => new CountryDecimalModel
            {
                CountryCode = d.CountryCode, Module = d.Module, UnitPriceDecimals = d.UnitPriceDecimals,
            }),
        ],
        DecimalSettings =
        [
            .. dto.DecimalSettings.Select(d => new ModuleDecimalModel
            {
                Module = d.Module, QtyDecimals = d.QtyDecimals, RoundingMode = d.RoundingMode,
            }),
        ],
        UpdatedAt = dto.UpdatedAt,
    };

    // Every row goes back; the API skips rows whose values did not change. A blank or fractional number goes as -1 or truncated,
    // which the API rejects (BC-E-422)
    public UpdateLocalizationSettingRequest ToRequest() => new(
        [.. Languages.Select(l => new LanguageSettingDto(l.LangCode, l.UseYn))],
        [.. CountryDecimals.Select(d => new CountryDecimalDto(d.CountryCode, d.Module, Whole(d.UnitPriceDecimals)))],
        [.. DecimalSettings.Select(d => new DecimalSettingDto(d.Module, Whole(d.QtyDecimals), d.RoundingMode ?? ""))],
        TaxCalcMode ?? "",
        UpdatedAt,
        DefaultLangCode ?? "",
        TimeZone ?? "",
        DateFormat ?? "",
        TaxIncludedDefault);

    private static int Whole(decimal? value) => value is { } v && v >= int.MinValue && v <= int.MaxValue ? (int)v : -1;
}

/// <summary>A language row: en is always in use (BC-BR-401).</summary>
public sealed class LanguageUseModel
{
    public string LangCode { get; set; } = "";
    public bool UseYn { get; set; }
}

/// <summary>Unit price decimals of a country and module (BC-BR-422). decimal? for QuroNumber.</summary>
public sealed class CountryDecimalModel
{
    public string CountryCode { get; set; } = "";
    public string Module { get; set; } = "";
    public decimal? UnitPriceDecimals { get; set; }
}

/// <summary>Quantity decimals and rounding mode of a module (BC-BR-422, BC-BR-424).</summary>
public sealed class ModuleDecimalModel
{
    public string Module { get; set; } = "";
    public decimal? QtyDecimals { get; set; }
    public string? RoundingMode { get; set; }
}
