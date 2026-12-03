using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Common.Auth;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Common.Auth;

/// <summary>Company of the request: token company claim, API key company, refresh (TASK-CORE-083, security.md "회사 격리").</summary>
public class CompanyContextTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "CORE-083-IT-01")]
    public async Task Login_Token_CarriesTheUsersCompany()
    {
        var login = await LoginAsync(factory.CreateClient());

        CompanyClaim(login.AccessToken).Should().Be(ApiFactory.CompanyId.ToString(CultureInfo.InvariantCulture));
    }

    [Fact, Trait("Id", "CORE-083-IT-02")]
    public async Task CompanyContext_UserToken_IsTheTokensCompany()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await LoginAsync(client)).AccessToken);

        (await client.GetFromJsonAsync<long>(CompanyProbeController.Path)).Should().Be(ApiFactory.CompanyId);
    }

    [Fact, Trait("Id", "CORE-083-IT-03")]
    public async Task CompanyContext_ApiKey_IsTheKeysCompany()
    {
        (await factory.NonAdmin().GetFromJsonAsync<long>(CompanyProbeController.Path)).Should().Be(ApiFactory.ApiKeyCompanyId);
    }

    [Fact, Trait("Id", "CORE-083-IT-04")]
    public async Task Token_WithoutCompanyClaim_Returns401Auth006()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SignToken(company: null));

        using var response = await client.GetAsync(CompanyProbeController.Path);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(AuthCodes.SessionExpired);
    }

    [Fact, Trait("Id", "CORE-083-IT-05")]
    public async Task Refresh_KeepsTheTokensCompany()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await LoginAsync(client)).AccessToken);

        using var response = await client.PostAsync(AuthRoutes.Refresh, null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshed = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        CompanyClaim(refreshed.AccessToken).Should().Be(ApiFactory.CompanyId.ToString(CultureInfo.InvariantCulture));
    }

    [Fact, Trait("Id", "CORE-083-IT-06")]
    public async Task Refresh_TokenOfAnotherCompany_Returns401Auth006()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SignToken(company: "2"));

        using var response = await client.PostAsync(AuthRoutes.Refresh, null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be(AuthCodes.SessionExpired);
    }

    private static async Task<LoginResponse> LoginAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.UserId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    private static string? CompanyClaim(string token) =>
        new JsonWebTokenHandler().ReadJsonWebToken(token).Claims.SingleOrDefault(c => c.Type == AuthClaims.Company)?.Value;

    /// <summary>A valid token of the admin user signed with the host's key, with the given company claim or none.</summary>
    private string SignToken(string? company)
    {
        var jwt = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var claims = new List<Claim> { new(AuthClaims.Subject, "7"), new(AuthClaims.Name, ApiFactory.UserId), new(AuthClaims.Role, "admin") };
        if (company is not null)
        {
            claims.Add(new Claim(AuthClaims.Company, company));
        }
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddHours(1),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)), SecurityAlgorithms.HmacSha256),
        });
    }
}

/// <summary>Test-only endpoint that returns the request's <see cref="ICompanyContext"/>. Real APIs never return the company id (api.md).</summary>
[ApiController, Route(Path)]
public sealed class CompanyProbeController(ICompanyContext company) : ControllerBase
{
    public const string Path = "api/test/company";

    [HttpGet]
    public long Get() => company.CompanyId;
}
