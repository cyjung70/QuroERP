using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Mm.ApPayments;

namespace QuroErp.Api.Tests.Mm.ApPayments;

/// <summary>
/// /api/mm/ap-payments access (MM-UC-020, BC-BR-214). The rules and the database behaviour are covered by the Domain tests and the
/// ApPaymentServiceTests on real PostgreSQL; these check that every change needs Full Access before anything is read.
/// </summary>
public class ApPaymentApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveApPaymentRequest Payment = new(1, new DateOnly(2026, 12, 4), "CHECK", null, null, null, 10m, null, [], null);

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Changes_WithoutFullAccess_Return403()
    {
        var client = factory.NonAdmin();

        var responses = new[]
        {
            await client.PostAsJsonAsync(ApPaymentRoutes.Base, Payment),
            await client.PutAsJsonAsync($"{ApPaymentRoutes.Base}/1", Payment),
            await client.DeleteAsync($"{ApPaymentRoutes.Base}/1?updatedAt=2026-12-04T00:00:00Z"),
        };

        responses.Select(r => r.StatusCode).Should().OnlyContain(s => s == HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task Reads_WithoutTheScreen_Return403_AndWithoutSignIn_Return401()
    {
        var client = factory.NonAdmin();

        (await client.GetAsync(ApPaymentRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{ApPaymentRoutes.Base}/1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{ApPaymentRoutes.Base}/{ApPaymentRoutes.OpenInvoices}?vendorId=1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(ApPaymentRoutes.Base)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
