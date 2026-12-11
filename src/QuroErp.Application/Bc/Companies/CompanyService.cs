using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Common;
using QuroErp.Application.Common.Auth;

namespace QuroErp.Application.Bc.Companies;

/// <summary>Company information (BC-UC-007, BC-BR-301~316). The company is one row made at installation; it is only read and changed.</summary>
public sealed class CompanyService(
    ICompanyRepository companies, ILocalizationRepository localization, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <exception cref="NotFoundException">BC-E-006 when there is no company.</exception>
    public async Task<CompanyDto> GetAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var company = await companies.FindAsync(false, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(CompanyLogoService.CompanyNotFoundCode);
        await uow.CommitAsync(cancellationToken);
        return company;
    }

    /// <summary>Saves the company and returns it as stored.</summary>
    /// <exception cref="BadRequestException">
    /// 400 BC-E-313 for a country other than US or KR, BC-E-439 when a default language or time zone is sent: the localization setting
    /// changes them (BC-BR-439).
    /// </exception>
    /// <exception cref="DomainException">422 BC-E-302, 303, 312, 316.</exception>
    /// <exception cref="ConflictException">409 BC-E-312 or 313 once trading started, BC-E-316 with unbilled shipments.</exception>
    /// <exception cref="ConcurrencyException">409 when the company changed after it was read (BC-BR-304).</exception>
    public async Task<CompanyDto> UpdateAsync(UpdateCompanyRequest request, string updatedBy, CancellationToken cancellationToken)
    {
        // BC-BR-439: the default language and time zone change on the localization setting only
        if (request.DefaultLangCode is not null || request.TimeZone is not null)
        {
            throw new BadRequestException(
                CompanyRules.LocalizationFieldCode,
                request.DefaultLangCode is not null ? nameof(request.DefaultLangCode) : nameof(request.TimeZone));
        }
        var fields = CompanyRules.Normalize(new CompanyFields(
            request.Name, request.Billto, request.Shipto, request.Contact, request.TelNo, request.FaxNo, request.Represent, request.Email,
            request.CountryCode, request.BaseCurrencyCode, null, null, request.BillingMode));
        if (fields.CountryCode is not { } country || !CompanyRules.Countries.Contains(country))
        {
            throw new BadRequestException(CompanyRules.CountryCode, fields.CountryCode ?? "");
        }

        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var current = await companies.FindAsync(true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(CompanyLogoService.CompanyNotFoundCode);
        if (current.UpdatedAt != request.UpdatedAt)
        {
            throw new ConcurrencyException();
        }
        fields = fields with { DefaultLangCode = current.DefaultLangCode, TimeZone = current.TimeZone };

        var currencies = await localization.FindCurrenciesAsync(uow.Transaction, cancellationToken);
        if (!currencies.Any(c => c.UseYn && c.CurrencyCode == fields.BaseCurrencyCode))
        {
            throw new DomainException(CompanyRules.BaseCurrencyCode, fields.BaseCurrencyCode ?? "");
        }

        // BC-BR-312, BC-BR-313: country and base currency are fixed once any transaction exists
        var countryChanged = country != current.CountryCode;
        if ((countryChanged || fields.BaseCurrencyCode != current.BaseCurrencyCode)
            && await companies.HasTransactionsAsync(companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw countryChanged
                ? new ConflictException(CompanyRules.CountryCode, country)
                : new ConflictException(CompanyRules.BaseCurrencyCode, fields.BaseCurrencyCode!);
        }
        if (CompanyRules.NeedsAllShipmentsBilled(current.BillingMode, fields.BillingMode!)
            && await companies.HasUnbilledShipmentsAsync(companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConflictException(CompanyRules.BillingModeCode, fields.BillingMode!);
        }

        if (!await companies.UpdateAsync(fields, request.UpdatedAt, updatedBy, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var saved = (await companies.FindAsync(false, companyContext.CompanyId, uow.Transaction, cancellationToken))!;
        await uow.CommitAsync(cancellationToken);
        return saved;
    }
}
