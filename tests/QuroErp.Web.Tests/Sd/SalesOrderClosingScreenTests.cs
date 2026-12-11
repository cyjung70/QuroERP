using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.SalesOrders;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Sales order closing screen /sd/sales-order-closing (SD-UC-005, TASK-SD-010) against a fake closing API.</summary>
public class SalesOrderClosingScreenTests : BunitContext
{
    private readonly FakeClosingApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesOrderClosingScreenTests()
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
        Services.AddHttpClient<SalesOrderClosingApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UT-013")]
    public void Open_ShowsTheLastClosingPeriod_AndTheNextStartDateLocked()
    {
        _api.Closings.Add(new SalesOrderClosingDto(7, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), DateTimeOffset.UtcNow, "kim"));

        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2026-12-01"));
        page.Field("sales-order-closing-header-last-from-dt").Value.Should().Be("2026-11-01");
        page.Field("sales-order-closing-header-last-close-dt").Value.Should().Be("2026-11-30");
        page.Field("sales-order-closing-header-start-dt").IsReadOnly.Should().BeTrue();
        page.Field("sales-order-closing-header-last-close-dt").IsReadOnly.Should().BeTrue();
        page.Field("sales-order-closing-header-end-dt").IsReadOnly.Should().BeFalse();
        page.Find("[data-testid=sales-order-closing-toolbar-cancel-closing]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "SD-UT-013"), Trait("Id", "SD-UC-005-T01")]
    public void Save_ClosesFromTheStartDateToTheClosingDate_AndShowsTheNextPeriod()
    {
        _api.Closings.Add(new SalesOrderClosingDto(7, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), DateTimeOffset.UtcNow, "kim"));
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2026-12-01"));

        page.Field("sales-order-closing-header-end-dt").Change("2026-12-31");
        page.Find("[data-testid=sales-order-closing-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("저장했습니다. 수주 3건을 마감했습니다."));
        _api.CloseRequests.Should().Equal(new CloseSalesOrdersRequest(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
        page.Field("sales-order-closing-header-last-from-dt").Value.Should().Be("2026-12-01");
        page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2027-01-01");
        page.Field("sales-order-closing-header-end-dt").Value.Should().BeNullOrEmpty();
    }

    [Fact, Trait("Id", "SD-UT-013")]
    public void FirstClosing_HasNoStartDate_AndNothingToCancel()
    {
        var page = RenderAs("admin");

        page.Field("sales-order-closing-header-start-dt").Value.Should().BeNullOrEmpty();
        page.Find("[data-testid=sales-order-closing-toolbar-cancel-closing]").HasAttribute("disabled").Should().BeTrue();

        page.Field("sales-order-closing-header-end-dt").Change("2026-11-30");
        page.Find("[data-testid=sales-order-closing-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.CloseRequests.Should().Equal(new CloseSalesOrdersRequest(null, new DateOnly(2026, 11, 30))));
    }

    [Fact, Trait("Id", "SD-UC-005-T02")]
    public void Save_WithoutClosingDate_IsNotSent()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=sales-order-closing-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().NotBeNullOrWhiteSpace());
        _api.CloseRequests.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-013"), Trait("Id", "SD-UC-005-T04")]
    public void Save_PeriodTheApiRejects_ShowsSdE013()
    {
        _api.CloseProblem = """{"status":422,"code":"SD-E-013","args":["2026-12-01","2026-11-15","2026-12-01"]}""";
        _api.Closings.Add(new SalesOrderClosingDto(7, null, new DateOnly(2026, 11, 30), DateTimeOffset.UtcNow, "kim"));
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2026-12-01"));

        page.Field("sales-order-closing-header-end-dt").Change("2026-11-15");
        page.Find("[data-testid=sales-order-closing-toolbar-save]").Click();

        page.WaitForAssertion(() => Message(page).Should().StartWith("마감 기간 2026-12-01 ~ 2026-11-15"));
    }

    [Fact, Trait("Id", "SD-UT-014")]
    public void CancelClosing_AsksFirst_ThenCancelsTheLastClosing_AndShowsTheOneBefore()
    {
        _api.Closings.Add(new SalesOrderClosingDto(8, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), DateTimeOffset.UtcNow, "kim"));
        _api.Closings.Add(new SalesOrderClosingDto(7, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), DateTimeOffset.UtcNow, "kim"));
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2027-01-01"));
        _confirm.Answer = false;

        page.Find("[data-testid=sales-order-closing-toolbar-cancel-closing]").Click();

        _confirm.Questions.Should().ContainSingle().Which.Should().StartWith("마지막 마감을 취소할까요?");
        _api.CancelRequests.Should().BeEmpty();

        _confirm.Answer = true;
        page.Find("[data-testid=sales-order-closing-toolbar-cancel-closing]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("마지막 마감을 취소했습니다."));
        _api.CancelRequests.Should().Equal(new CancelSalesOrderClosingRequest(8));
        page.Field("sales-order-closing-header-last-close-dt").Value.Should().Be("2026-11-30");
        page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2026-12-01");
    }

    [Fact, Trait("Id", "SD-UT-014")]
    public void CancelClosing_NotTheLast_ShowsSdE014()
    {
        _api.CancelProblem = """{"status":409,"code":"SD-E-014","args":["2026-12-31"]}""";
        _api.Closings.Add(new SalesOrderClosingDto(8, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), DateTimeOffset.UtcNow, "kim"));
        var page = RenderAs("admin");
        page.WaitForAssertion(() => page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2027-01-01"));

        page.Find("[data-testid=sales-order-closing-toolbar-cancel-closing]").Click();

        page.WaitForAssertion(() => Message(page).Should().Be("마지막 마감(2026-12-31)만 취소할 수 있습니다."));
    }

    [Fact, Trait("Id", "SD-UT-013")]
    public void UserWithoutFullAccess_SeesThePeriod_ButCannotCloseOrCancel()
    {
        _api.Closings.Add(new SalesOrderClosingDto(7, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), DateTimeOffset.UtcNow, "kim"));

        var page = RenderAs("user");

        page.WaitForAssertion(() => page.Field("sales-order-closing-header-start-dt").Value.Should().Be("2026-12-01"));
        page.Find("[data-testid=sales-order-closing-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=sales-order-closing-toolbar-cancel-closing]").HasAttribute("disabled").Should().BeTrue();
    }

    private IRenderedComponent<SalesOrderClosing> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<SalesOrderClosing>();
        page.WaitForElement("[data-testid=sales-order-closing-header-end-dt]");
        page.WaitForAssertion(() => _api.ListCalls.Should().BeGreaterThan(0));
        return page;
    }

    private static string Message(IRenderedComponent<SalesOrderClosing> page) =>
        page.Find("[data-testid=sales-order-closing-message]").TextContent.Trim();

    /// <summary>Closing API over a list of closings, latest first. Close adds one and cancel removes the latest.</summary>
    private sealed class FakeClosingApi : HttpMessageHandler
    {
        public List<SalesOrderClosingDto> Closings { get; } = [];

        public List<CloseSalesOrdersRequest> CloseRequests { get; } = [];

        public List<CancelSalesOrderClosingRequest> CancelRequests { get; } = [];

        public int ListCalls { get; private set; }

        public string? CloseProblem { get; set; }

        public string? CancelProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/" + SalesOrderClosingRoutes.Base)
            {
                ListCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Closings.ToList()) };
            }
            if (request.Method == HttpMethod.Post && path == $"/{SalesOrderClosingRoutes.Base}/{SalesOrderClosingRoutes.Close}")
            {
                var close = (await request.Content!.ReadFromJsonAsync<CloseSalesOrdersRequest>(cancellationToken))!;
                CloseRequests.Add(close);
                if (CloseProblem is not null)
                {
                    return Problem(HttpStatusCode.UnprocessableEntity, CloseProblem);
                }
                Closings.Insert(0, new SalesOrderClosingDto(Closings.Count + 100, close.FromDt, close.CloseDt!.Value, DateTimeOffset.UtcNow, "kim"));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new CloseSalesOrdersResult(Closings[0].Id, 3)) };
            }
            if (request.Method == HttpMethod.Post && path == $"/{SalesOrderClosingRoutes.Base}/{SalesOrderClosingRoutes.Cancel}")
            {
                CancelRequests.Add((await request.Content!.ReadFromJsonAsync<CancelSalesOrderClosingRequest>(cancellationToken))!);
                if (CancelProblem is not null)
                {
                    return Problem(HttpStatusCode.Conflict, CancelProblem);
                }
                Closings.RemoveAt(0);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new CancelSalesOrderClosingResult(2)) };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Problem(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, null, "application/problem+json") };
    }
}
