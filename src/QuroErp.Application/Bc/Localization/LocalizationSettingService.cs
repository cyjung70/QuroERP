using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Bc.Localization;

namespace QuroErp.Application.Bc.Localization;

/// <summary>
/// The localization setting screen (BC-UC-027): language use, country unit price decimals, module quantity decimals
/// and rounding mode, the tax calculation unit, and the company default language, time zone, date format and VAT included default
/// (BC-BR-439). Languages and country unit price decimals are shared by every company; the rest is the signed-in company's
/// (TASK-CORE-094).
/// </summary>
/// <param name="clock">Forgets the cached company time zone after it changed; null in tests that do not need it.</param>
public sealed class LocalizationSettingService(
    ILocalizationRepository localization, ILocalizationSettingRepository settings, IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext, IBusinessClock? clock = null)
{
    /// <summary>Every language with its use, decimals and tax calculation unit. Without a company the US profile defaults apply.</summary>
    public async Task<LocalizationSettingDto> GetAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(uow, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Saves the listed rows in one transaction. Users of a language switched off move to their own company's default language
    /// (BC-BR-403).
    /// </summary>
    /// <exception cref="Domain.Common.DomainException">
    /// BC-E-401 en off or unknown language, BC-E-403 the default language of any company off, BC-E-422 decimals out of range or unknown row,
    /// BC-E-424 unknown rounding mode.
    /// </exception>
    /// <exception cref="BadRequestException">
    /// BC-E-314 default language not in use, BC-E-318 unknown time zone, BC-E-438 unknown date format, BC-E-549 VAT included default
    /// outside KR.
    /// </exception>
    /// <exception cref="ConflictException">BC-E-425 when decimals that documents use are reduced (BC-BR-425).</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored version.</exception>
    /// <exception cref="NotFoundException">BC-E-006 when there is no company yet.</exception>
    public async Task<LocalizationSettingDto> UpdateAsync(
        UpdateLocalizationSettingRequest request, string updatedBy, CancellationToken cancellationToken)
    {
        var requestedCountryDecimals = request.CountryDecimals
            .Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)).ToList();
        var requestedSettings = request.DecimalSettings
            .Select(d => new DecimalSetting(d.Module, d.QtyDecimals, Rounding.ParseMode(d.RoundingMode))).ToList();

        var companyId = companyContext.CompanyId;
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        if (await settings.GetVersionAsync(forUpdate: true, companyId, uow.Transaction, cancellationToken) != request.UpdatedAt)
        {
            throw new ConcurrencyException();
        }
        var company = await localization.FindCompanyAsync(companyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(CompanyLogoService.CompanyNotFoundCode);
        var defaults = Defaults(request, company);

        // Languages are shared: no company's stored default language may be switched off (BC-BR-403, TASK-CORE-094), so a company
        // that moves to another default switches the old one off in a later save. The new default must be in use once the change is
        // saved (BC-BR-314)
        var languages = (await localization.FindLanguagesAsync(uow.Transaction, cancellationToken))
            .ToDictionary(l => l.LangCode, l => l.UseYn);
        var requestedLanguages = request.Languages.Select(l => (l.LangCode, l.UseYn)).ToList();
        var turnedOff = LocalizationSettingRules.EnsureLanguages(languages, requestedLanguages, defaults.DefaultLangCode);
        foreach (var defaultLangCode in await settings.FindDefaultLangCodesAsync(uow.Transaction, cancellationToken))
        {
            LocalizationSettingRules.EnsureLanguages(languages, requestedLanguages, defaultLangCode);
        }
        var inUseAfter = new Dictionary<string, bool>(languages);
        foreach (var (langCode, useYn) in requestedLanguages)
        {
            inUseAfter[langCode] = useYn;
        }
        if (!inUseAfter.GetValueOrDefault(defaults.DefaultLangCode))
        {
            throw new BadRequestException(CompanyRules.DefaultLanguageCode, defaults.DefaultLangCode);
        }

        var currentCountryDecimals = (await localization.FindCountryDecimalsAsync(uow.Transaction, cancellationToken))
            .Select(d => new CountryDecimal(d.CountryCode, d.Module, d.UnitPriceDecimals)).ToList();
        var currentSettings = (await localization.FindDecimalSettingsAsync(companyId, uow.Transaction, cancellationToken))
            .Select(d => new DecimalSetting(d.Module, d.QtyDecimals, Rounding.ParseMode(d.RoundingMode))).ToList();
        var currencyCountries = (await localization.FindCurrenciesAsync(uow.Transaction, cancellationToken))
            .ToDictionary(c => c.CurrencyCode, c => c.CountryCode, StringComparer.Ordinal);
        // Country unit price decimals are shared, so every company's documents keep them; module decimals only the company's
        var documentCurrencies = new Dictionary<string, IReadOnlyCollection<string?>>();
        var companyDocumentCurrencies = new Dictionary<string, IReadOnlyCollection<string?>>();
        foreach (var module in DecimalModule.All)
        {
            documentCurrencies[module] = await settings.FindDocumentCurrenciesAsync(
                module, allCompanies: true, companyId, uow.Transaction, cancellationToken);
            companyDocumentCurrencies[module] = await settings.FindDocumentCurrenciesAsync(
                module, allCompanies: false, companyId, uow.Transaction, cancellationToken);
        }
        var inUse = LocalizationSettingRules.FindReducedInUse(
            currentCountryDecimals, requestedCountryDecimals, currentSettings, requestedSettings, company.CountryCode, currencyCountries,
            m => documentCurrencies[m], m => companyDocumentCurrencies[m]);
        if (inUse is not null)
        {
            throw new ConflictException(LocalizationSettingRules.DecimalsInUseCode, inUse);
        }

        await settings.UpdateLanguagesAsync(
            request.Languages.Select(l => new LanguageUseRow(l.LangCode, l.UseYn)).ToList(), updatedBy, uow.Transaction, cancellationToken);
        if (turnedOff.Count > 0)
        {
            await settings.MoveUserLanguagesAsync(turnedOff, updatedBy, uow.Transaction, cancellationToken);
        }
        await settings.UpdateCountryDecimalsAsync(
            requestedCountryDecimals.Select(d => new CountryDecimalRow(d.CountryCode, d.Module, d.UnitPriceDecimals)).ToList(),
            updatedBy, uow.Transaction, cancellationToken);
        await settings.UpdateDecimalSettingsAsync(
            requestedSettings.Select(s => new DecimalSettingRow(s.Module, s.QtyDecimals, Rounding.ToCode(s.RoundingMode))).ToList(),
            updatedBy, companyId, uow.Transaction, cancellationToken);
        await settings.UpdateTaxCalcModeAsync(request.TaxCalcMode, updatedBy, companyId, uow.Transaction, cancellationToken);
        await settings.UpdateCompanyDefaultsAsync(defaults, updatedBy, companyId, uow.Transaction, cancellationToken);

        var dto = await ReadAsync(uow, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        if (defaults.TimeZone != company.TimeZone)
        {
            // The business date follows the new time zone from the next call (BC-BR-318)
            clock?.Reset();
        }
        return dto;
    }

    // The company values the request sets; null keeps the stored value (BC-BR-314, 318, 438, 549, 550)
    private static CompanyDefaultsRow Defaults(UpdateLocalizationSettingRequest request, CompanyLocalizationRow company)
    {
        var defaults = new CompanyDefaultsRow(
            request.DefaultLangCode?.Trim().ToLowerInvariant() ?? company.DefaultLangCode,
            request.TimeZone?.Trim() ?? company.TimeZone,
            request.DateFormat?.Trim() ?? company.DateFormat,
            request.TaxIncludedDefault ?? company.TaxIncludedDefault);
        if (request.TimeZone is not null && !CompanyRules.IsKnownTimeZone(defaults.TimeZone))
        {
            throw new BadRequestException(CompanyRules.TimeZoneCode, defaults.TimeZone);
        }
        if (!LocalizationSettingRules.IsDateFormat(defaults.DateFormat))
        {
            throw new BadRequestException(LocalizationSettingRules.DateFormatCode, defaults.DateFormat);
        }
        if (!LocalizationSettingRules.AllowsTaxIncludedDefault(company.CountryCode, defaults.TaxIncludedDefault))
        {
            throw new BadRequestException(LocalizationSettingRules.TaxIncludedDefaultCode, company.CountryCode);
        }
        return defaults;
    }

    private async Task<LocalizationSettingDto> ReadAsync(IUnitOfWork uow, CancellationToken cancellationToken)
    {
        var companyId = companyContext.CompanyId;
        var company = await localization.FindCompanyAsync(companyId, uow.Transaction, cancellationToken);
        var languages = await localization.FindLanguagesAsync(uow.Transaction, cancellationToken);
        var countryDecimals = await localization.FindCountryDecimalsAsync(uow.Transaction, cancellationToken);
        var decimals = await localization.FindDecimalSettingsAsync(companyId, uow.Transaction, cancellationToken);
        var version = await settings.GetVersionAsync(forUpdate: false, companyId, uow.Transaction, cancellationToken);

        var profile = CountryProfiles.Get(company?.CountryCode ?? CountryProfiles.Us);
        return new LocalizationSettingDto(
            profile.CountryCode,
            company?.BaseCurrencyCode ?? profile.BaseCurrencyCode,
            company?.DefaultLangCode ?? profile.DefaultLangCode,
            company?.TaxCalcMode ?? TaxCalcMode.Document,
            languages.Select(l => new LanguageSettingDto(l.LangCode, l.UseYn)).ToList(),
            countryDecimals.Select(d => new CountryDecimalDto(d.CountryCode, d.Module, d.UnitPriceDecimals)).ToList(),
            decimals.Select(d => new DecimalSettingDto(d.Module, d.QtyDecimals, d.RoundingMode)).ToList(),
            version,
            company?.TimeZone ?? profile.DefaultTimeZone,
            company?.DateFormat ?? profile.DateFormat,
            company?.TaxIncludedDefault ?? false);
    }
}
