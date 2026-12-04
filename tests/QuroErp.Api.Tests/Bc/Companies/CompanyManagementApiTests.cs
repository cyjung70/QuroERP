using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Bc.Companies;

namespace QuroErp.Api.Tests.Bc.Companies;

/// <summary>
/// The company list and a new company on the company management area (TASK-CORE-101, BC-BR-301): Full Access on the company
/// screen, 201 with the first admin's temporary password, 409 for a used code, and no delete or code change (405).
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
            new QuroErp.Application.Bc.Companies.NewCompanyRow("KRCO", "Quro Korea", "KR", "KRW", "ko", "Asia/Seoul"));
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
}
