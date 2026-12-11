using System.Data;
using FluentAssertions;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Common;
using QuroErp.Application.Tests.Bc.Localization;
using QuroErp.Application.Tests.Common;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Tests.Bc.Companies;

/// <summary>Company information (BC-UC-007, BC-BR-301~316) with fake storage.</summary>
public class CompanyServiceTests
{
    private static readonly DateTimeOffset Read = new(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly UpdateCompanyRequest Request = new(
        "Quro", "1 Main St", null, null, "010-0000-0000", null, "Kim", "info@quro.kr", "KR", "KRW", null, null, "WITH_SHIPMENT", Read);

    private readonly FakeCompanies _companies = new();
    private readonly FakeLocalizationRepository _localization = new();
    private readonly FakeUnitOfWorkFactory _uow = new();
    private readonly CompanyService _service;

    public CompanyServiceTests() => _service = new CompanyService(_companies, _localization, _uow, new FixedCompanyContext());

    [Fact, Trait("Id", "BC-UT-301")]
    public async Task Get_WithoutACompany_IsNotFoundBcE006()
    {
        _companies.Company = null;

        (await FluentActions.Awaiting(() => _service.GetAsync(None)).Should().ThrowAsync<NotFoundException>())
            .Which.Code.Should().Be(CompanyLogoService.CompanyNotFoundCode);
    }

    [Fact, Trait("Id", "BC-UC-007-T01")]
    public async Task Update_SavesNormalizedValues_AndCommits()
    {
        var saved = await _service.UpdateAsync(Request with { Name = " Quro Korea " }, "kim", None);

        saved.Name.Should().Be("Quro Korea");
        saved.Represent.Should().Be("Kim");
        saved.UpdatedAt.Should().BeAfter(Read);
        _uow.Commits.Should().Be(1);
    }

    [Theory, Trait("Id", "BC-UC-027-T09"), Trait("Rule", "BC-BR-439")]
    [InlineData("America/New_York", null, "TimeZone")]
    [InlineData("Asia/Seoul", null, "TimeZone")]
    [InlineData(null, "en", "DefaultLangCode")]
    public async Task Update_WithATimeZoneOrDefaultLanguage_Is400BcE439_AndWritesNothing(string? timeZone, string? language, string field)
    {
        var act = () => _service.UpdateAsync(Request with { TimeZone = timeZone, DefaultLangCode = language }, "kim", None);

        var error = (await act.Should().ThrowAsync<BadRequestException>()).Which;
        error.Code.Should().Be(CompanyRules.LocalizationFieldCode);
        error.Args.Should().Equal(field);
        _companies.Writes.Should().Be(0);
        _uow.Commits.Should().Be(0);
    }

    [Fact, Trait("Id", "BC-UT-439"), Trait("Rule", "BC-BR-439")]
    public async Task Update_KeepsTheStoredTimeZoneAndDefaultLanguage()
    {
        var saved = await _service.UpdateAsync(Request with { CountryCode = "US", BaseCurrencyCode = "USD" }, "kim", None);

        (saved.TimeZone, saved.DefaultLangCode).Should().Be(("Asia/Seoul", "ko"));
    }
    [Fact, Trait("Id", "BC-UC-007-T02")]
    public async Task Update_WithoutAName_IsBcE302_AndWritesNothing()
    {
        var act = () => _service.UpdateAsync(Request with { Name = " " }, "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CompanyRules.InvalidNameCode);
        _companies.Writes.Should().Be(0);
        _uow.Commits.Should().Be(0);
    }

    [Fact, Trait("Id", "BC-UC-007-T03")]
    public async Task Update_WithAStaleUpdatedAt_Is409()
    {
        var act = () => _service.UpdateAsync(Request with { UpdatedAt = Read.AddSeconds(-1) }, "kim", None);

        await act.Should().ThrowAsync<ConcurrencyException>();
        _companies.Writes.Should().Be(0);
    }

    [Fact, Trait("Id", "BC-UC-007-T04")]
    public async Task Update_WithACurrencyNotInUse_Is422()
    {
        var act = () => _service.UpdateAsync(Request with { BaseCurrencyCode = "EUR" }, "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("BC-E-312");
    }
    [Theory, Trait("Id", "BC-UT-313")]
    [InlineData("JP")]
    [InlineData(null)]
    public async Task Update_WithAnUnsupportedCountry_Is400BcE313(string? country)
    {
        var act = () => _service.UpdateAsync(Request with { CountryCode = country }, "kim", None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be(CompanyRules.CountryCode);
    }

    [Fact, Trait("Id", "BC-UT-313")]
    public async Task Update_ChangingTheCountryAfterTrading_Is409BcE313()
    {
        _companies.HasTransactions = true;

        var act = () => _service.UpdateAsync(
            Request with { CountryCode = "US", BaseCurrencyCode = "USD" }, "kim", None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(CompanyRules.CountryCode);
    }

    [Fact, Trait("Id", "BC-UT-312")]
    public async Task Update_ChangingTheBaseCurrencyAfterTrading_Is409BcE312()
    {
        _companies.HasTransactions = true;

        var act = () => _service.UpdateAsync(Request with { BaseCurrencyCode = "USD" }, "kim", None);

        var error = (await act.Should().ThrowAsync<ConflictException>()).Which;
        error.Code.Should().Be(CompanyRules.BaseCurrencyCode);
        error.Args.Should().Equal("USD");
    }

    [Fact, Trait("Id", "BC-UT-312")]
    public async Task Update_ChangingCountryAndCurrencyBeforeTrading_IsAllowed()
    {
        var saved = await _service.UpdateAsync(
            Request with { CountryCode = "us", BaseCurrencyCode = "usd" }, "kim", None);

        (saved.CountryCode, saved.BaseCurrencyCode).Should().Be(("US", "USD"));
    }

    [Fact, Trait("Id", "BC-UT-312")]
    public async Task Update_KeepingCountryAndCurrency_DoesNotLookForTrading()
    {
        _companies.HasTransactions = true;

        await _service.UpdateAsync(Request with { Name = "Quro Korea" }, "kim", None);

        _companies.TradingChecks.Should().Be(0);
    }

    [Fact, Trait("Id", "BC-UT-316")]
    public async Task Update_BackToWithShipment_WithUnbilledShipments_Is409BcE316()
    {
        _companies.Company = _companies.Company! with { BillingMode = CompanyRules.Separate };
        _companies.HasUnbilledShipments = true;

        var act = () => _service.UpdateAsync(Request, "kim", None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be(CompanyRules.BillingModeCode);
    }

    [Fact, Trait("Id", "BC-UT-316")]
    public async Task Update_ToSeparate_WithUnbilledShipments_IsAllowed()
    {
        _companies.HasUnbilledShipments = true;

        var saved = await _service.UpdateAsync(Request with { BillingMode = "SEPARATE" }, "kim", None);

        saved.BillingMode.Should().Be("SEPARATE");
    }

    private sealed class FakeCompanies : ICompanyRepository
    {
        public CompanyDto? Company { get; set; } = new(
            "Quro", null, null, null, null, null, null, null, "KR", "KRW", "ko", "Asia/Seoul", "WITH_SHIPMENT", false, Read, "setup", Read, "setup");

        public bool HasTransactions { get; set; }

        public bool HasUnbilledShipments { get; set; }

        public int Writes { get; private set; }

        public int TradingChecks { get; private set; }

        public Task<CompanyDto?> FindAsync(bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Task.FromResult(Company);

        public Task<bool> UpdateAsync(
            CompanyFields fields, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Writes++;
            if (Company is null || Company.UpdatedAt != expectedUpdatedAt)
            {
                return Task.FromResult(false);
            }
            Company = new CompanyDto(
                fields.Name!, fields.Billto, fields.Shipto, fields.Contact, fields.TelNo, fields.FaxNo, fields.Represent, fields.Email,
                fields.CountryCode!, fields.BaseCurrencyCode!, fields.DefaultLangCode!, fields.TimeZone!,
                fields.BillingMode!, Company.HasLogo, Company.CreatedAt, Company.CreatedBy, Company.UpdatedAt.AddMinutes(1), updatedBy);
            return Task.FromResult(true);
        }

        public Task<bool> HasTransactionsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            TradingChecks++;
            return Task.FromResult(HasTransactions);
        }

        public Task<bool> HasUnbilledShipmentsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(HasUnbilledShipments);

        public Task<CompanyLogoRow?> FindLogoAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> UpdateLogoAsync(
            byte[] image, string contentType, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> DeleteLogoAsync(string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
