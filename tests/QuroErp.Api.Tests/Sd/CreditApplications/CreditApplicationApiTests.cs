using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Sd.CreditApplications;

namespace QuroErp.Api.Tests.Sd.CreditApplications;

/// <summary>
/// /api/sd/sales-invoices/{id}/credit-applications access (SD-UC-030, BC-BR-214). The rules and the database behaviour are covered
/// by the Domain tests and the CreditApplicationServiceTests on real PostgreSQL; these check that a save needs Full Access and a
/// read needs the screen before anything is read.
/// </summary>
public class CreditApplicationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveCreditApplicationRequest Save = new(new DateOnly(2026, 12, 5), [new(null, 2, 10m)], DateTimeOffset.UnixEpoch);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task ASave_WithoutFullAccess_Returns403()
    {
        var response = await factory.NonAdmin().PutAsJsonAsync($"{CreditApplicationRoutes.Of(1)}?applyFlag=I", Save);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task AReadWithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        (await factory.NonAdmin().GetAsync($"{CreditApplicationRoutes.Of(1)}?applyFlag=I")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(CreditApplicationRoutes.Of(1))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
