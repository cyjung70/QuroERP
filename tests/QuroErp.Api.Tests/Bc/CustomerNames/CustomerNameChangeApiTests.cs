using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Bc.CustomerNames;

/// <summary>
/// /api/bc/change-customer-name access (BC-UC-016, SD-BR-313, BC-BR-214). The rules and the database behaviour are covered by the
/// Domain tests and CustomerNameChangeServiceTests on real PostgreSQL; these check the screen path policy runs before anything is
/// read. A request the policy lets through and that model binding refuses answers 400; one the policy stops answers 403 first.
/// </summary>
public class CustomerNameChangeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly string Preview = $"{CustomerNameChangeRoutes.Base}/{CustomerNameChangeRoutes.Preview}?customerId=1&newName=ACME";

    // customerId is not a number: 400 from model binding, which runs after the screen check
    private static readonly string BadPreview = $"{CustomerNameChangeRoutes.Base}/{CustomerNameChangeRoutes.Preview}?customerId=x&newName=ACME";
    private static readonly object BadChange = new { customerId = "x", newName = "ACME" };

    [Fact, Trait("Id", "BC-UC-016-T04"), Trait("Id", "SD-UT-313")]
    public async Task WithoutTheMenu_ThePreviewAndTheChange_Return403()
    {
        var client = factory.NonAdmin();

        var preview = await client.GetAsync(Preview);
        var change = await client.PostAsJsonAsync(
            CustomerNameChangeRoutes.Base, new ChangeCustomerNameRequest { CustomerId = 1, NewName = "ACME WEST" });

        preview.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        change.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await change.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
    }

    [Fact, Trait("Id", "BC-UC-016-T04"), Trait("Id", "SD-UT-313")]
    public async Task WithTheMenuReadOnly_ThePreviewIsAllowed_ButTheChangeReturns403()
    {
        await using var fresh = Granted((ScreenPaths.ChangeCustomerName, false));
        var client = fresh.NonAdmin();

        (await client.GetAsync(BadPreview)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var change = await client.PostAsJsonAsync(CustomerNameChangeRoutes.Base, BadChange);
        change.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await change.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
    }

    [Fact, Trait("Id", "SD-UT-313")]
    public async Task WithFullAccessOnTheMenu_TheChangeIsAllowed()
    {
        await using var fresh = Granted((ScreenPaths.ChangeCustomerName, true));

        (await fresh.NonAdmin().PostAsJsonAsync(CustomerNameChangeRoutes.Base, BadChange)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact, Trait("Id", "BC-UC-016-T04"), Trait("Id", "SD-UT-313")]
    public async Task FullAccessOnTheCustomerMaster_DoesNotOpenTheNameChange()
    {
        await using var fresh = Granted((ScreenPaths.Customer, true));
        var client = fresh.NonAdmin();

        (await client.GetAsync(BadPreview)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync(CustomerNameChangeRoutes.Base, BadChange)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "SD-UT-313")]
    public async Task WithoutSignIn_ThePreviewAndTheChange_Return401()
    {
        var client = factory.CreateClient();

        (await client.GetAsync(Preview)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync(CustomerNameChangeRoutes.Base, new ChangeCustomerNameRequest { CustomerId = 1, NewName = "ACME" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // A fresh host whose API key role (manager) has the given screens, Full Access or read only
    private static ApiFactory Granted(params (string Path, bool FullAccess)[] screens)
    {
        var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.AddRange(screens.Select(s => ("manager", new RoleMenuGrant(s.Path, s.FullAccess))));
        return fresh;
    }
}
