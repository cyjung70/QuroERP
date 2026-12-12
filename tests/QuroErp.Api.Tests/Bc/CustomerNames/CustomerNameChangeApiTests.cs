using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Sd.Customers;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Sd.Customers;

namespace QuroErp.Api.Tests.Bc.CustomerNames;

/// <summary>
/// /api/bc/change-customer-name access (BC-UC-016, SD-BR-313, BC-BR-214). The rules and the database behaviour are covered by the
/// Domain tests and CustomerNameChangeServiceTests on real PostgreSQL; these check the screen path policy runs before anything is
/// read, and the 409 of a change the user did not confirm. A request the policy lets through and that model binding refuses answers 400; one the policy stops answers 403 first.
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

    [Theory, Trait("Id", "BC-UC-016-T05"), Trait("Id", "SD-UT-313")]
    [InlineData("BETA", "RENAME", null)] // a rename was confirmed, now a merge
    [InlineData("GAMMA", "MERGE", 12L)] // a merge was confirmed, now a rename
    [InlineData("BETA", "MERGE", 13L)] // another target customer
    [InlineData("BETA", "MERGE", null)]
    [InlineData("BETA", null, 12L)] // no confirmed mode
    [InlineData("GAMMA", null, null)]
    public async Task AChangeTheUserDidNotConfirm_Returns409_AndChangesNothing(string newName, string? expectedMode, long? expectedTargetId)
    {
        var (response, calls) = await ChangeAsync(newName, expectedMode, expectedTargetId);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-004");
        calls.Should().NotContain([nameof(ICustomerRepository.RenameAsync), nameof(ICustomerRepository.MergeAsync)]);
    }

    [Theory, Trait("Id", "BC-UC-016-T05"), Trait("Id", "SD-UT-313")]
    [InlineData("GAMMA", "RENAME", null, nameof(ICustomerRepository.RenameAsync))]
    [InlineData("BETA", "MERGE", 12L, nameof(ICustomerRepository.MergeAsync))]
    public async Task TheConfirmedChange_Returns200_AndRuns(string newName, string expectedMode, long? expectedTargetId, string ran)
    {
        var (response, calls) = await ChangeAsync(newName, expectedMode, expectedTargetId);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CustomerNameChangeResultDto>())!.Mode.Should().Be(expectedMode);
        calls.Should().Contain(ran);
    }

    [Fact, Trait("Id", "SD-UT-310")]
    public async Task TheSameName_Returns422_BeforeTheConfirmationCheck()
    {
        var (response, _) = await ChangeAsync("ALPHA", null, null);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("SD-E-310");
    }

    // The change of customer ALPHA (11) as the admin, where BETA (12) exists too, and the repository methods it called
    private async Task<(HttpResponseMessage Response, IReadOnlyList<string> Calls)> ChangeAsync(
        string newName, string? expectedMode, long? expectedTargetId)
    {
        var customers = DispatchProxy.Create<ICustomerRepository, CustomersProxy>();
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(customers)));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = (await factory.AdminAsync()).DefaultRequestHeaders.Authorization;
        var response = await client.PostAsJsonAsync(CustomerNameChangeRoutes.Base, new ChangeCustomerNameRequest
        {
            CustomerId = 11,
            NewName = newName,
            ExpectedMode = expectedMode,
            ExpectedTargetCustomerId = expectedTargetId,
        });
        return (response, ((CustomersProxy)(object)customers).Calls);
    }

    /// <summary>Customers ALPHA (11) and BETA (12); only the methods of the name change answer.</summary>
    public class CustomersProxy : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            return targetMethod.Name switch
            {
                nameof(ICustomerRepository.FindAsync) => Task.FromResult((long)args![0]! switch
                {
                    11 => Row(11, "ALPHA"),
                    12 => Row(12, "BETA"),
                    _ => null,
                }),
                nameof(ICustomerRepository.FindIdByNameAsync) => Task.FromResult<long?>((string)args![0]! switch
                {
                    "ALPHA" => 11,
                    "BETA" => 12,
                    _ => null,
                }),
                nameof(ICustomerRepository.RenameAsync) => Task.FromResult(true),
                nameof(ICustomerRepository.MergeAsync) or nameof(ICustomerRepository.CountDocumentsAsync) =>
                    Task.FromResult(new CustomerDocumentCounts(1, 2, 3, 4, 5)),
                _ => throw new NotSupportedException(targetMethod.Name),
            };
        }

        private static CustomerRow? Row(long id, string name) =>
            new(id, name, new CustomerFields(), 0, null, DateTimeOffset.UnixEpoch, "t", DateTimeOffset.UnixEpoch, "t");
    }

    // A fresh host whose API key role (manager) has the given screens, Full Access or read only
    private static ApiFactory Granted(params (string Path, bool FullAccess)[] screens)
    {
        var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.AddRange(screens.Select(s => ("manager", new RoleMenuGrant(s.Path, s.FullAccess))));
        return fresh;
    }
}
