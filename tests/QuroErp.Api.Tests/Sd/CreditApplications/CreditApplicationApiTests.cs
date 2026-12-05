using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Application.Bc.Roles;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Tests.Sd.CreditApplications;

/// <summary>
/// /api/sd/sales-invoices/{id}/credit-applications and /api/sd/credit-applications access (SD-UC-030, SD-UC-031, BC-BR-214). The
/// rules and the database behaviour are covered by the Domain tests and the CreditApplicationServiceTests on real PostgreSQL; these
/// check that the path picks the screen, that a save needs Full Access on it and a read needs the screen before anything is read.
/// A request the screen check lets through and that is refused before anything is read answers 400 (no lines, model validation)
/// or 422 (bad ids); one the check stops answers 403 first.
/// </summary>
public class CreditApplicationApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly SaveCreditApplicationRequest Save = new(new DateOnly(2026, 12, 5), [new(null, 2, 10m)], DateTimeOffset.UnixEpoch);

    // Lines is required: 400 from model validation, which runs after the screen check
    private static readonly SaveCreditApplicationRequest NoLines = new(new DateOnly(2026, 12, 5), null!, DateTimeOffset.UnixEpoch);

    private static string Window(string flag) => $"{CreditApplicationRoutes.Of(1)}?applyFlag={flag}";

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task ASave_WithoutFullAccess_Returns403()
    {
        var response = await factory.NonAdmin().PutAsJsonAsync(Window("I"), Save);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task AReadWithoutTheScreen_Returns403_AndWithoutSignIn_Returns401()
    {
        (await factory.NonAdmin().GetAsync(Window("I"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.NonAdmin().GetAsync(Window("C"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.NonAdmin().GetAsync($"{CreditApplicationRoutes.History}?salesInvoiceIds=1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.CreateClient().GetAsync(CreditApplicationRoutes.Of(1))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.CreateClient().GetAsync($"{CreditApplicationRoutes.History}?salesInvoiceIds=1")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "SD-UT-260"), Trait("Id", "BC-UT-214")]
    public async Task PathC_UsesTheReceiptApplyScreen_AndPathI_TheInvoiceApplyScreen()
    {
        await using var fresh = Granted((ScreenPaths.CreditMemoApplyReceipt, true));
        var client = fresh.NonAdmin();

        (await client.PutAsJsonAsync(Window("C"), NoLines)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync(Window("c"), NoLines)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync(Window("I"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(Window("I"), NoLines)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(CreditApplicationRoutes.Of(1), NoLines)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{CreditApplicationRoutes.History}?salesInvoiceIds=x")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact, Trait("Id", "SD-UT-260"), Trait("Id", "BC-UT-214")]
    public async Task TheInvoiceApplyScreen_DoesNotOpenPathC_OrTheHistory()
    {
        await using var fresh = Granted((ScreenPaths.CreditMemoApply, true));
        var client = fresh.NonAdmin();

        (await client.PutAsJsonAsync(Window("I"), NoLines)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync(Window("C"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync(Window("C"), NoLines)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync($"{CreditApplicationRoutes.History}?salesInvoiceIds=1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-214")]
    public async Task ReadingTheReceiptApplyScreen_ReadsTheHistory_ButCannotSavePathC()
    {
        await using var fresh = Granted((ScreenPaths.CreditMemoApplyReceipt, false));
        var client = fresh.NonAdmin();

        var save = await client.PutAsJsonAsync(Window("C"), NoLines);
        var history = await client.GetAsync($"{CreditApplicationRoutes.History}?salesInvoiceIds=");

        save.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await save.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
        history.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await history.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-005");
    }

    // A fresh host whose API key role (manager) has the given screens, Full Access or read only
    private static ApiFactory Granted(params (string Path, bool FullAccess)[] screens)
    {
        var fresh = new ApiFactory();
        fresh.Roles.ExtraGrants.AddRange(screens.Select(s => ("manager", new RoleMenuGrant(s.Path, s.FullAccess))));
        return fresh;
    }
}
