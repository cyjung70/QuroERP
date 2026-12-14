using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Users;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Bc.Companies;

/// <summary>
/// A company to make: code, name, country, time zone, the first admin's user ID, base currency and default language. An empty time
/// zone, currency or language is the country's default.
/// </summary>
public sealed record NewCompany(
    string? CompanyCode, string? Name, string? CountryCode, string? TimeZone, string? AdminUserId, string? BaseCurrencyCode = null,
    string? DefaultLangCode = null);

/// <summary>The company made, with the first admin and its temporary password, shown once.</summary>
public sealed record CreatedCompany(long CompanyId, string CompanyCode, long AdminId, string AdminUserId, string TemporaryPassword);

/// <summary>
/// Makes a company with its basic data in one transaction (TASK-CORE-090, BC-BR-301): the company row with the country values
/// (BC-BR-313, BC-BR-318), the basic data and the first admin with a temporary password that must be changed at first sign-in.
/// The company management screen (TASK-CORE-101) calls it; the install command does the same with --set-country.
/// </summary>
public sealed class CompanyBasicDataService(
    ICompanyBasicDataRepository companies,
    ILocalizationRepository localization,
    IAuthSettingRepository settings,
    IPasswordHashService passwords,
    SystemAdminGuard systemAdmins,
    IUnitOfWorkFactory unitOfWork)
{
    /// <summary>The company code in the path is not a company (404).</summary>
    public const string CompanyNotFoundCode = "Common-E-006";

    /// <summary>Every company in code order, for the company management area (BC-BR-301).</summary>
    public async Task<IReadOnlyList<CompanySummaryDto>> ListAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        return await companies.FindAllAsync(uow.Transaction, cancellationToken);
    }

    /// <exception cref="DomainException">BC-E-301 (code), BC-E-302 (name), BC-E-313 (country), BC-E-312 (base currency not in use),
    /// BC-E-314 (language not in use), BC-E-318 (time zone) or BC-E-122 (admin user ID).</exception>
    /// <exception cref="ConflictException">BC-E-301 when the company code is used.</exception>
    public async Task<CreatedCompany> CreateAsync(NewCompany request, string createdBy, CancellationToken cancellationToken)
    {
        var code = CompanyRules.NormalizeCode(request.CompanyCode);
        var name = CompanyRules.Normalize(new CompanyFields(
            request.Name, null, null, null, null, null, null, null, null, null, null, null, null)).Name!;
        var profile = CountryProfiles.Get(request.CountryCode?.Trim().ToUpperInvariant());
        var timeZone = string.IsNullOrWhiteSpace(request.TimeZone) ? profile.DefaultTimeZone : request.TimeZone.Trim();
        if (!CompanyRules.IsKnownTimeZone(timeZone))
        {
            throw new DomainException(CompanyRules.TimeZoneCode, timeZone);
        }
        var adminUserId = UserAccount.NormalizeUserId(request.AdminUserId);

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        // Currencies and languages are shared; the company screen checks them the same way (BC-BR-313, BC-BR-314)
        var currency = string.IsNullOrWhiteSpace(request.BaseCurrencyCode)
            ? profile.BaseCurrencyCode : request.BaseCurrencyCode.Trim().ToUpperInvariant();
        if (!(await localization.FindCurrenciesAsync(tx, cancellationToken)).Any(c => c.UseYn && c.CurrencyCode == currency))
        {
            throw new DomainException(CompanyRules.BaseCurrencyCode, currency);
        }
        var language = string.IsNullOrWhiteSpace(request.DefaultLangCode) ? profile.DefaultLangCode : request.DefaultLangCode.Trim();
        if (!(await localization.FindLanguagesAsync(tx, cancellationToken)).Any(l => l.UseYn && l.LangCode == language))
        {
            throw new DomainException(CompanyRules.DefaultLanguageCode, language);
        }

        await companies.LockAsync(tx, cancellationToken);
        if (await companies.CodeExistsAsync(code, tx, cancellationToken))
        {
            throw new ConflictException(CompanyRules.InvalidCodeCode, code);
        }

        var companyId = await companies.InsertCompanyAsync(
            new NewCompanyRow(code, name, profile.CountryCode, currency, language, timeZone, profile.DateFormat),
            createdBy, tx, cancellationToken);
        await companies.CreateBasicDataAsync(profile.CountryCode, profile.DefaultDecimalSettings, createdBy, companyId, tx, cancellationToken);

        var temporaryPassword = TemporaryPassword.Create(await settings.GetAsync(tx, cancellationToken) ?? new AuthSetting());
        var adminId = await companies.InsertAdminAsync(
            adminUserId, passwords.Hash(temporaryPassword), createdBy, companyId, tx, cancellationToken)
            ?? throw new InvalidOperationException($"Company {code} has no admin role: the Seed rows of the first company are missing.");

        await uow.CommitAsync(cancellationToken);
        return new CreatedCompany(companyId, code, adminId, adminUserId, temporaryPassword);
    }

    /// <summary>
    /// Puts a company out of use or back in use (BC-BR-323). Deactivating raises the token version of its users in the same
    /// transaction, so their sessions end at the next refresh; nobody signs in to it until it is activated again. Its data stays.
    /// Changing a company to the state it already has changes nothing.
    /// </summary>
    /// <param name="appUserId">The signed-in user, who must be a system admin (BC-BR-322).</param>
    /// <param name="companyId">The signed-in company, which cannot be deactivated.</param>
    /// <exception cref="ForbiddenException">403 BC-E-322 when the user is not a system admin.</exception>
    /// <exception cref="NotFoundException">404 Common-E-006 when no company has the code.</exception>
    /// <exception cref="BadRequestException">400 BC-E-323 for the signed-in company or the last active company with a system admin.</exception>
    public async Task SetActiveAsync(
        string companyCode, bool active, long appUserId, long companyId, string updatedBy, CancellationToken cancellationToken)
    {
        var code = companyCode.Trim().ToUpperInvariant();
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var tx = uow.Transaction;
        await systemAdmins.EnsureAsync(appUserId, companyId, tx, cancellationToken);
        var states = await companies.LockStatesAsync(tx, cancellationToken);
        var target = states.FirstOrDefault(s => s.CompanyCode == code) ?? throw new NotFoundException(CompanyNotFoundCode, code);
        if (target.Active == active)
        {
            await uow.CommitAsync(cancellationToken);
            return;
        }
        if (!active && !CompanyActivation.CanDeactivate(target, companyId, states))
        {
            throw new BadRequestException(CompanyActivation.CannotDeactivateCode, target.CompanyCode);
        }

        await companies.SetActiveAsync(target.Id, active, updatedBy, tx, cancellationToken);
        if (!active)
        {
            await companies.RaiseTokenVersionsAsync(target.Id, tx, cancellationToken);
        }
        await uow.CommitAsync(cancellationToken);
    }
}
