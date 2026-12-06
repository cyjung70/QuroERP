using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Bc.CustomerNames;

namespace QuroErp.Api.Tests.Bc.CustomerNames;

/// <summary>
/// /api/bc/change-customer-name access (BC-UC-016, SD-BR-313). The rules and the database behaviour are covered by the Domain tests
/// and CustomerNameChangeServiceTests on real PostgreSQL; these check the permission is checked before anything is read.
/// </summary>
public class CustomerNameChangeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact, Trait("Id", "BC-UC-016-T04"), Trait("Id", "SD-UT-313")]
    public async Task TheChange_WithoutTheCustomerChangePermission_Returns403()
    {
        var response = await factory.NonAdmin().PostAsJsonAsync(
            CustomerNameChangeRoutes.Base, new ChangeCustomerNameRequest { CustomerId = 1, NewName = "ACME WEST" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "SD-UT-313")]
    public async Task WithoutSignIn_ThePreviewAndTheChange_Return401()
    {
        var client = factory.CreateClient();

        (await client.GetAsync($"{CustomerNameChangeRoutes.Base}/{CustomerNameChangeRoutes.Preview}?customerId=1&newName=ACME"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync(CustomerNameChangeRoutes.Base, new ChangeCustomerNameRequest { CustomerId = 1, NewName = "ACME" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
