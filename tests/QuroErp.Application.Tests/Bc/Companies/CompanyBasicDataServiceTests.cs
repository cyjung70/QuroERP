using System.Data;
using FluentAssertions;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Tests.Bc.Localization;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Tests.Bc.Companies;

/// <summary>Making a company with its basic data and first admin, and the company list (TASK-CORE-090, TASK-CORE-101, BC-BR-301).</summary>
public class CompanyBasicDataServiceTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly FakeCompanyBasicDataRepository _companies = new();
    private readonly FakeLocalizationRepository _localization = new();
    private readonly FakeAuthSettingRepository _settings = new();
    private readonly FakePasswordHashService _passwords = new();
    private readonly FakeUnitOfWorkFactory _unitOfWork = new();

    private CompanyBasicDataService Service => new(_companies, _localization, _settings, _passwords, _unitOfWork);

    [Fact, Trait("Id", "CORE-090-UT-01"), Trait("Rule", "BC-BR-301"), Trait("Rule", "BC-BR-313")]
    public async Task Create_KrCompany_TakesTheCountryDefaults_AndMakesTheAdminInOneTransaction()
    {
        var created = await Service.CreateAsync(new NewCompany(" krco ", " Quro Korea ", "kr", null, " Admin "), "root", None);

        created.Should().BeEquivalentTo(new { CompanyId = 2L, CompanyCode = "KRCO", AdminId = 20L, AdminUserId = "admin" });
        _companies.Inserted.Should().Equal(new NewCompanyRow("KRCO", "Quro Korea", "KR", "KRW", "ko", "Asia/Seoul"));
        _companies.BasicData.Should().Equal((2L, "KR", "MM:2,SD:0"));
        _companies.Admins.Should().Equal((2L, "admin", "hash:" + created.TemporaryPassword));
        _companies.Locks.Should().Be(1);
        _unitOfWork.Commits.Should().Be(1);
    }

    [Fact, Trait("Id", "CORE-090-UT-02"), Trait("Rule", "BC-BR-059")]
    public async Task Create_TemporaryPassword_MeetsTheStrictestPasswordPolicy()
    {
        _settings.Setting = new AuthSetting { PasswordMinLength = 24, PasswordRequiredCategories = 4 };

        var created = await Service.CreateAsync(new NewCompany("US2", "Quro US", "US", "America/Chicago", "admin"), "root", None);

        created.TemporaryPassword.Should().HaveLength(24);
        PasswordPolicy.FirstViolation(created.TemporaryPassword, "admin", _settings.Setting, () => false).Should().BeNull();
        _companies.Inserted.Single().TimeZone.Should().Be("America/Chicago");
    }

    [Fact, Trait("Id", "CORE-090-UT-03"), Trait("Rule", "BC-BR-301")]
    public async Task Create_UsedCode_Is409BcE301_AndMakesNothing()
    {
        _companies.Codes.Add("KRCO");

        var act = () => Service.CreateAsync(new NewCompany("krco", "Quro Korea", "KR", null, "admin"), "root", None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Should().BeEquivalentTo(new { Code = "BC-E-301", Args = new object[] { "KRCO" } });
        _companies.Inserted.Should().BeEmpty();
        _unitOfWork.Commits.Should().Be(0);
    }

    [Theory, Trait("Id", "CORE-090-UT-04")]
    [InlineData("BAD CODE", "Quro", "KR", null, "admin", "BC-E-301")]
    [InlineData("KRCO", " ", "KR", null, "admin", "BC-E-302")]
    [InlineData("KRCO", "Quro", "JP", null, "admin", "BC-E-313")]
    [InlineData("KRCO", "Quro", "KR", "Korea Standard Time", "admin", "BC-E-318")]
    [InlineData("KRCO", "Quro", "KR", null, " ", "BC-E-122")]
    public async Task Create_BadValue_IsRefusedBeforeTheTransaction(
        string code, string name, string country, string? timeZone, string adminUserId, string expected)
    {
        var act = () => Service.CreateAsync(new NewCompany(code, name, country, timeZone, adminUserId), "root", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(expected);
        _companies.Locks.Should().Be(0);
    }

    [Fact, Trait("Id", "CORE-101-UT-01"), Trait("Rule", "BC-BR-301")]
    public async Task Create_ChosenCurrencyAndLanguage_AreSaved()
    {
        await Service.CreateAsync(new NewCompany("KRCO", "Quro Korea", "KR", null, "admin", " usd ", " en "), "root", None);

        _companies.Inserted.Should().Equal(new NewCompanyRow("KRCO", "Quro Korea", "KR", "USD", "en", "Asia/Seoul"));
    }

    [Theory, Trait("Id", "CORE-101-UT-02"), Trait("Rule", "BC-BR-313"), Trait("Rule", "BC-BR-314")]
    [InlineData("EUR", null, "BC-E-312")]
    [InlineData(null, "xx", "BC-E-314")]
    public async Task Create_CurrencyOrLanguageNotInUse_IsRefusedBeforeTheLock(string? currency, string? language, string expected)
    {
        _localization.Languages.Add(new("xx", 9, false));

        var act = () => Service.CreateAsync(new NewCompany("KRCO", "Quro Korea", "KR", null, "admin", currency, language), "root", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(expected);
        _companies.Locks.Should().Be(0);
        _companies.Inserted.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-101-UT-03"), Trait("Rule", "BC-BR-301")]
    public async Task List_ReturnsEveryCompany()
    {
        await Service.CreateAsync(new NewCompany("KRCO", "Quro Korea", "KR", null, "admin"), "root", None);

        (await Service.ListAsync(None)).Select(c => c.CompanyCode).Should().Equal("KRCO");
    }

    [Fact, Trait("Id", "CORE-090-UT-05")]
    public async Task Create_NoAdminRole_FailsWithoutCommitting()
    {
        _companies.HasAdminRole = false;

        var act = () => Service.CreateAsync(new NewCompany("KRCO", "Quro Korea", "KR", null, "admin"), "root", None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _unitOfWork.Commits.Should().Be(0);
    }

    private sealed class FakeCompanyBasicDataRepository : ICompanyBasicDataRepository
    {
        public HashSet<string> Codes { get; } = ["MAIN"];

        public List<NewCompanyRow> Inserted { get; } = [];

        public List<(long, string, string)> BasicData { get; } = [];

        public List<(long, string, string)> Admins { get; } = [];

        public int Locks { get; private set; }

        public bool HasAdminRole { get; set; } = true;

        public Task LockAsync(IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Locks++;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<CompanySummaryDto>> FindAllAsync(IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CompanySummaryDto>>(
                [.. Inserted.Select((c, i) => new CompanySummaryDto(i + 2, c.CompanyCode, c.Name, c.CountryCode))]);

        public Task<bool> CodeExistsAsync(string companyCode, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Codes.Contains(companyCode));

        public Task<long> InsertCompanyAsync(NewCompanyRow company, string createdBy, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Inserted.Add(company);
            Codes.Add(company.CompanyCode);
            return Task.FromResult((long)Codes.Count);
        }

        public Task CreateBasicDataAsync(
            string countryCode, IReadOnlyList<DecimalSetting> decimals, string createdBy, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken)
        {
            BasicData.Add((companyId, countryCode, string.Join(",", decimals.Select(d => $"{d.Module}:{d.QtyDecimals}"))));
            return Task.CompletedTask;
        }

        public Task<long?> InsertAdminAsync(
            string userId, string passwordHash, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            if (!HasAdminRole)
            {
                return Task.FromResult<long?>(null);
            }
            Admins.Add((companyId, userId, passwordHash));
            return Task.FromResult<long?>(companyId * 10);
        }
    }
}
