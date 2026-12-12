using System.Data;
using QuroErp.Application.Bc.Localization;

namespace QuroErp.Application.Tests.Bc.Localization;

/// <summary>
/// Records the writes; document lines exist only for the modules in DocumentCurrencies (every company), with those currencies.
/// The signed-in company's own lines are CompanyDocumentCurrencies, or DocumentCurrencies when that has no module entry.
/// </summary>
internal sealed class FakeLocalizationSettingRepository : ILocalizationSettingRepository
{
    public DateTimeOffset Version { get; set; } = new(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);

    public Dictionary<string, IReadOnlyList<string?>> DocumentCurrencies { get; } = [];

    public Dictionary<string, IReadOnlyList<string?>> CompanyDocumentCurrencies { get; } = [];

    /// <summary>Default languages of every company (FindDefaultLangCodesAsync).</summary>
    public List<string> DefaultLangCodes { get; } = [];

    /// <summary>The company of every call that takes one.</summary>
    public List<long> CompanyIds { get; } = [];

    public List<bool> VersionLocks { get; } = [];

    public List<LanguageUseRow> Languages { get; } = [];

    public List<CountryDecimalRow> CountryDecimals { get; } = [];

    public List<DecimalSettingRow> DecimalSettings { get; } = [];

    public string? TaxCalcMode { get; private set; }

    public List<IReadOnlyList<string>> UserMoves { get; } = [];

    public string? UpdatedBy { get; private set; }

    public Task<DateTimeOffset> GetVersionAsync(bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        VersionLocks.Add(forUpdate);
        return Task.FromResult(Version);
    }

    public Task<IReadOnlyList<string?>> FindDocumentCurrenciesAsync(
        string moduleCode, bool allCompanies, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        return Task.FromResult(
            (!allCompanies ? CompanyDocumentCurrencies.GetValueOrDefault(moduleCode) : null)
            ?? DocumentCurrencies.GetValueOrDefault(moduleCode)
            ?? []);
    }

    public Task UpdateLanguagesAsync(IReadOnlyList<LanguageUseRow> languages, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Languages.AddRange(languages);
        UpdatedBy = updatedBy;
        return Task.CompletedTask;
    }

    public Task UpdateCountryDecimalsAsync(
        IReadOnlyList<CountryDecimalRow> countryDecimals, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CountryDecimals.AddRange(countryDecimals);
        return Task.CompletedTask;
    }

    public Task UpdateDecimalSettingsAsync(
        IReadOnlyList<DecimalSettingRow> settings, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        DecimalSettings.AddRange(settings);
        return Task.CompletedTask;
    }

    public Task UpdateTaxCalcModeAsync(string taxCalcMode, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        TaxCalcMode = taxCalcMode;
        return Task.CompletedTask;
    }

    /// <summary>The company defaults of the last UpdateCompanyDefaultsAsync.</summary>
    public CompanyDefaultsRow? CompanyDefaults { get; private set; }

    public Task UpdateCompanyDefaultsAsync(
        CompanyDefaultsRow defaults, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        CompanyDefaults = defaults;
        return Task.CompletedTask;
    }

    public Task<int> MoveUserLanguagesAsync(
        IReadOnlyList<string> fromLangCodes, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        UserMoves.Add(fromLangCodes);
        return Task.FromResult(1);
    }

    public Task<IReadOnlyList<string>> FindDefaultLangCodesAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(DefaultLangCodes);
}
