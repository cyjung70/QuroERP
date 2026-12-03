using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Users;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Bc.Companies;

/// <summary>A company to make: code, name, country, time zone (null = country default) and the first admin's user ID.</summary>
public sealed record NewCompany(string? CompanyCode, string? Name, string? CountryCode, string? TimeZone, string? AdminUserId);

/// <summary>The company made, with the first admin and its temporary password, shown once.</summary>
public sealed record CreatedCompany(long CompanyId, string CompanyCode, long AdminId, string AdminUserId, string TemporaryPassword);

/// <summary>
/// Makes a company with its basic data in one transaction (TASK-CORE-090, BC-BR-301): the company row with the country values
/// (BC-BR-313, BC-BR-318), the basic data and the first admin with a temporary password that must be changed at first sign-in.
/// The company management screen (TASK-CORE-101) calls it; the install command does the same with --set-country.
/// </summary>
public sealed class CompanyBasicDataService(
    ICompanyBasicDataRepository companies,
    IAuthSettingRepository settings,
    IPasswordHashService passwords,
    IUnitOfWorkFactory unitOfWork)
{
    /// <exception cref="DomainException">BC-E-301 (code), BC-E-302 (name), BC-E-313 (country), BC-E-318 (time zone) or
    /// BC-E-122 (admin user ID).</exception>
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
        await companies.LockAsync(tx, cancellationToken);
        if (await companies.CodeExistsAsync(code, tx, cancellationToken))
        {
            throw new ConflictException(CompanyRules.InvalidCodeCode, code);
        }

        var companyId = await companies.InsertCompanyAsync(
            new NewCompanyRow(code, name, profile.CountryCode, profile.BaseCurrencyCode, profile.DefaultLangCode, timeZone),
            createdBy, tx, cancellationToken);
        await companies.CreateBasicDataAsync(profile.CountryCode, profile.DefaultDecimalSettings, createdBy, companyId, tx, cancellationToken);

        var temporaryPassword = TemporaryPassword.Create(await settings.GetAsync(tx, cancellationToken) ?? new AuthSetting());
        var adminId = await companies.InsertAdminAsync(
            adminUserId, passwords.Hash(temporaryPassword), createdBy, companyId, tx, cancellationToken)
            ?? throw new InvalidOperationException($"Company {code} has no admin role: the Seed rows of the first company are missing.");

        await uow.CommitAsync(cancellationToken);
        return new CreatedCompany(companyId, code, adminId, adminUserId, temporaryPassword);
    }
}
