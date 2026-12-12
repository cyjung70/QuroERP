using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.Inventory;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Inventory;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Inventory closing cancel screen /mm/inventory-closing-cancel (MM-UC-030, TASK-MM-044) against a fake closing API.</summary>
public class InventoryClosingCancelScreenTests : BunitContext
{
    private const string MonthField = "inventory-closing-cancel-header-last-closed-month";
    private const string CancelButton = "[data-testid=inventory-closing-cancel-toolbar-cancel]";

    private readonly FakeClosingApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public InventoryClosingCancelScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<InventoryClosingApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UT-406")]
    public void Open_ShowsTheLastClosedMonthLocked_AndCancelIsEnabled()
    {
        _api.ClosedMonths.AddRange(["2026-10", "2026-11"]);

        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.Field(MonthField).Value.Should().Be("2026-11"));
        page.Field(MonthField).IsReadOnly.Should().BeTrue();
        page.Find(CancelButton).HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=inventory-closing-cancel-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UT-403")]
    public void NoClosedMonth_ShowsNone_AndCancelIsDisabled()
    {
        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.Field(MonthField).Value.Should().Be("없음"));
        page.Find(CancelButton).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UT-404"), Trait("Id", "MM-UT-403")]
    public void Cancel_AsksFirst_ThenReopensTheLastMonth_AndShowsTheOneBefore()
    {
        _api.ClosedMonths.AddRange(["2026-10", "2026-11"]);
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field(MonthField).Value.Should().Be("2026-11"));
        _confirm.Answer = false;

        page.Find(CancelButton).Click();

        _confirm.Questions.Should().ContainSingle().Which.Should().StartWith("2026-11 마감을 취소할까요?");
        _api.CancelRequests.Should().BeEmpty();

        _confirm.Answer = true;
        page.Find(CancelButton).Click();

        page.WaitForAssertion(() => Message(page).Should().Be("2026-11 마감을 취소했습니다."));
        _api.CancelRequests.Should().Equal(new CancelClosingRequest("2026-11"));
        page.Field(MonthField).Value.Should().Be("2026-10");
        page.Find(CancelButton).HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "MM-UT-403")]
    public void Cancel_AfterAnotherUserChangedTheClosing_ShowsCommonE004()
    {
        _api.ClosedMonths.Add("2026-11");
        _api.CancelProblem = (HttpStatusCode.Conflict, """{"status":409,"code":"Common-E-004","args":[]}""");
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field(MonthField).Value.Should().Be("2026-11"));

        page.Find(CancelButton).Click();

        page.WaitForAssertion(() => Message(page).Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "MM-UT-415"), Trait("Id", "MM-UC-030-T01")]
    public void Cancel_WithoutFullAccessOnTheCancelMenu_ShowsThePermissionMessage()
    {
        _api.ClosedMonths.Add("2026-11");
        _api.CancelProblem = (HttpStatusCode.Forbidden, """{"status":403}""");
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field(MonthField).Value.Should().Be("2026-11"));

        page.Find(CancelButton).Click();

        page.WaitForAssertion(() => Message(page).Should().NotBeNullOrWhiteSpace());
        page.Field(MonthField).Value.Should().Be("2026-11");
    }

    [Fact, Trait("Id", "MM-UT-415")]
    public void UserWithoutFullAccess_SeesTheMonth_ButCannotCancel()
    {
        _api.ClosedMonths.Add("2026-11");

        var page = RenderAs("user");

        page.WaitForAssertion(() => page.Field(MonthField).Value.Should().Be("2026-11"));
        page.Find(CancelButton).HasAttribute("disabled").Should().BeTrue();
    }

    private IRenderedComponent<InventoryClosingCancel> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<InventoryClosingCancel>();
        page.WaitForElement($"[data-testid={MonthField}]");
        page.WaitForAssertion(() => _api.GetCalls.Should().BeGreaterThan(0));
        return page;
    }

    private static string Message(IRenderedComponent<InventoryClosingCancel> page) =>
        page.Find("[data-testid=inventory-closing-cancel-message]").TextContent.Trim();

    /// <summary>Closing API over the closed months, oldest first. Cancel removes the last one.</summary>
    private sealed class FakeClosingApi : HttpMessageHandler
    {
        public List<string> ClosedMonths { get; } = [];

        public List<CancelClosingRequest> CancelRequests { get; } = [];

        public int GetCalls { get; private set; }

        public (HttpStatusCode Status, string Body)? CancelProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/" + InventoryClosingRoutes.Base)
            {
                GetCalls++;
                var last = ClosedMonths.Count == 0 ? null : ClosedMonths[^1];
                var next = last is null ? null : DateTime.ParseExact(last, "yyyy-MM", CultureInfo.InvariantCulture).AddMonths(1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new InventoryClosingDto(last, next, null, false)) };
            }
            if (request.Method == HttpMethod.Post && path == "/" + InventoryClosingRoutes.Cancel)
            {
                var cancel = (await request.Content!.ReadFromJsonAsync<CancelClosingRequest>(cancellationToken))!;
                CancelRequests.Add(cancel);
                if (CancelProblem is { } problem)
                {
                    return new HttpResponseMessage(problem.Status) { Content = new StringContent(problem.Body, null, "application/problem+json") };
                }
                ClosedMonths.RemoveAt(ClosedMonths.Count - 1);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new CancelClosingResult(cancel.YearMonth)) };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
