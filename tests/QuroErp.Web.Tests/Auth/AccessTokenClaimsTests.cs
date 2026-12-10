using System.Text;
using FluentAssertions;
using QuroErp.Web.Auth;

namespace QuroErp.Web.Tests.Auth;

/// <summary>The Web host reads the company of the session's token to keep its caches apart per company (TASK-CORE-091).</summary>
public class AccessTokenClaimsTests
{
    [Theory, Trait("Id", "CORE-091-WT-02")]
    [InlineData("""{"sub":"5","company":"7"}""", 7L)]
    [InlineData("""{"sub":"5","company":12}""", 12L)]
    [InlineData("""{"sub":"5"}""", null)]
    [InlineData("""{"company":"0"}""", null)]
    [InlineData("""{"company":"x"}""", null)]
    public void CompanyId_IsTheCompanyClaim(string payload, long? expected)
    {
        AccessTokenClaims.CompanyId($"{Part("""{"alg":"HS256"}""")}.{Part(payload)}.sig").Should().Be(expected);
    }

    [Theory, Trait("Id", "CORE-091-WT-03")]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("a.!!!.c")]
    [InlineData("a.e30.c.d")]
    public void CompanyId_OfAnUnreadableToken_IsNull(string token)
    {
        AccessTokenClaims.CompanyId(token).Should().BeNull();
    }

    private static string Part(string json) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
