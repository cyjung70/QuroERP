using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Bc.Companies;

/// <summary>
/// The company list and a new company on the company management area (TASK-CORE-101, BC-BR-301): Full Access on the company
/// screen, 201 with the first admin's temporary password, 409 for a used code, and no delete or code change (405).
/// Deactivating and activating a company, and saving the shared security settings, need a system admin (TASK-CORE-103,
/// BC-BR-309, BC-BR-322, BC-BR-323).
/// </summary>
public class CompanyManagementApiTests
{
    private static readonly CreateCompanyRequest Request = new("krco", "Quro Korea", "KR", null, null, null, "admin");

    [Fact, Trait("Id", "CORE-101-IT-02"), Trait("Rule", "BC-BR-301")]
    public async Task List_WithFullAccess_ReturnsCodeNameAndCountry()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        var list = await client.GetFromJsonAsync<List<CompanySummaryDto>>(CompanyRoutes.List);

        list.Should().Equal(new CompanySummaryDto(ApiFactory.CompanyId, ApiFactory.CompanyCode, ApiFactory.CompanyName, "KR"));
    }

    [Fact, Trait("Id", "CORE-101-IT-03"), Trait("Rule", "BC-BR-301")]
    public async Task Create_Returns201WithTheTemporaryPassword_AndTheListShowsTheCompany()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(CompanyRoutes.List, Request);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<CompanyCreatedDto>())!;
        created.Id.Should().Be(2);
        created.AdminTempPassword.Should().NotBeNullOrWhiteSpace();
        factory.CompanyList.Inserted.Should().ContainSingle().Which.Should().Be(
            new QuroErp.Application.Bc.Companies.NewCompanyRow("KRCO", "Quro Korea", "KR", "KRW", "ko", "Asia/Seoul", "yyyy-MM-dd"));
        (await client.GetFromJsonAsync<List<CompanySummaryDto>>(CompanyRoutes.List))!.Select(c => c.CompanyCode)
            .Should().Equal("KRCO", ApiFactory.CompanyCode);
    }

    [Theory, Trait("Id", "CORE-101-IT-04"), Trait("Rule", "BC-BR-301")]
    [InlineData("main", HttpStatusCode.Conflict, "BC-E-301")]
    [InlineData("BAD CODE", HttpStatusCode.UnprocessableEntity, "BC-E-301")]
    public async Task Create_UsedOrBadCode_IsRefused(string code, HttpStatusCode status, string expected)
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(CompanyRoutes.List, Request with { CompanyCode = code });

        response.StatusCode.Should().Be(status);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(expected);
        factory.CompanyList.Inserted.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-101-IT-05")]
    public async Task Create_WithAnUnknownProperty_Returns400()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsJsonAsync(
            CompanyRoutes.List, new { companyCode = "KRCO", name = "Quro", countryCode = "KR", adminUserId = "admin", isSystemAdmin = true });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.CompanyList.Inserted.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-101-IT-06"), Trait("Rule", "BC-BR-305")]
    public async Task ListAndCreate_WithoutFullAccess_Return403()
    {
        await using var factory = new ApiFactory();
        var client = factory.NonAdmin();

        using var list = await client.GetAsync(CompanyRoutes.List);
        using var create = await client.PostAsJsonAsync(CompanyRoutes.List, Request);

        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        create.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        factory.CompanyList.Inserted.Should().BeEmpty();
    }

    [Theory, Trait("Id", "CORE-101-IT-07"), Trait("Rule", "BC-BR-301")]
    [InlineData("DELETE")]
    [InlineData("PUT")]
    public async Task DeletingACompanyOrChangingItsCode_Returns405(string method)
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), CompanyRoutes.List));

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
    }

    [Fact, Trait("Id", "CORE-103-IT-04"), Trait("Rule", "BC-BR-309"), Trait("Rule", "BC-BR-322")]
    public async Task SecuritySettings_SavedByAnAdminWhoIsNotASystemAdmin_Returns403BcE322()
    {
        await using var factory = new ApiFactory();
        var client = await factory.PlainAdminAsync();

        using var response = await client.PutAsJsonAsync(
            AuthSettingRoutes.Base, CompanyApiTests.ToDto(new AuthSetting { MaxFailedAttempts = 3 }, factory.AuthSettingUpdatedAt));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("BC-E-322");
    }

    [Fact, Trait("Id", "CORE-103-IT-05"), Trait("Rule", "BC-BR-323")]
    public async Task DeactivateAndActivate_Return204_TheListShowsTheState_AndDeactivateEndsTheUsersTokens()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        (await client.PostAsJsonAsync(CompanyRoutes.List, Request)).EnsureSuccessStatusCode();

        using var deactivated = await client.PostAsync(CompanyRoutes.DeactivatePath("krco"), null);
        var list = await client.GetFromJsonAsync<List<CompanySummaryDto>>(CompanyRoutes.List);
        using var activated = await client.PostAsync(CompanyRoutes.ActivatePath("KRCO"), null);

        deactivated.StatusCode.Should().Be(HttpStatusCode.NoContent);
        activated.StatusCode.Should().Be(HttpStatusCode.NoContent);
        list!.Single(c => c.CompanyCode == "KRCO").Active.Should().BeFalse();
        factory.CompanyList.TokenRaises.Should().Equal(2L);
        factory.CompanyList.Rows.Single(c => c.CompanyCode == "KRCO").Active.Should().BeTrue();
    }

    [Theory, Trait("Id", "CORE-103-IT-06"), Trait("Rule", "BC-BR-323")]
    [InlineData("MAIN", HttpStatusCode.BadRequest, "BC-E-323")]
    [InlineData("NONE", HttpStatusCode.NotFound, "Common-E-006")]
    public async Task Deactivate_TheSignedInCompanyOrAnUnknownCode_IsRefused(string code, HttpStatusCode status, string expected)
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var response = await client.PostAsync(CompanyRoutes.DeactivatePath(code), null);

        response.StatusCode.Should().Be(status);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(expected);
        factory.CompanyList.Rows.Should().OnlyContain(c => c.Active);
    }

    [Fact, Trait("Id", "CORE-103-IT-07"), Trait("Rule", "BC-BR-322")]
    public async Task DeactivateOrActivate_WithoutASystemAdmin_Returns403()
    {
        await using var factory = new ApiFactory();
        factory.CompanyList.Rows.Add(new(2, "KRCO", "Quro Korea", "KR", false));
        var plain = await factory.PlainAdminAsync();

        using var deactivate = await plain.PostAsync(CompanyRoutes.DeactivatePath(ApiFactory.CompanyCode), null);
        using var activate = await plain.PostAsync(CompanyRoutes.ActivatePath("KRCO"), null);
        using var apiClient = await factory.NonAdmin().PostAsync(CompanyRoutes.ActivatePath("KRCO"), null);

        deactivate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await deactivate.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("BC-E-322");
        activate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        apiClient.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        factory.CompanyList.Rows.Single(c => c.CompanyCode == "KRCO").Active.Should().BeFalse();
    }
}
