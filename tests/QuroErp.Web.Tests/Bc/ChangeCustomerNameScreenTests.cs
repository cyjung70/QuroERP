using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.CustomerNames;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Customer name change screen /bc/change-customer-name (BC-UC-016, TASK-BC-032) against fake APIs.</summary>
public class ChangeCustomerNameScreenTests : BunitContext
{
    private const string FromField = "[data-testid=change-customer-name-header-from-c-name]";
    private const string ToField = "[data-testid=change-customer-name-header-to-c-name]";
    private const string SaveButton = "[data-testid=change-customer-name-toolbar-save]";

    private readonly FakeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public ChangeCustomerNameScreenTests()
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
        Services.AddHttpClient<CustomerApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerNameChangeApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UT-302"), Trait("Id", "SD-UT-311"), Trait("Id", "SD-UT-313"), Trait("Id", "BC-UC-016-T01")]
    public void Rename_ShowsTheCountsFirst_ThenRuns_AndShowsTheResult()
    {
        var page = RenderAs("admin");

        Save(page, "alpha", " gamma & co ");

        page.WaitForAssertion(() => Message(page).Should().Be(
            "고객 ALPHA의 이름을 GAMMA & CO(으)로 바꿨습니다. 수주 1건, 출하 2건, 송장·Credit Memo 3건, 입금 4건, 기초 잔액 5건"));
        _confirm.Questions.Should().ContainSingle().Which.Should()
            .StartWith("고객 ALPHA의 이름을 GAMMA & CO(으)로 바꿉니다.").And.Contain("수주 1건, 출하 2건, 송장·Credit Memo 3건, 입금 4건, 기초 잔액 5건");
        _api.Changes.Should().Equal(new ChangeCustomerNameRequest { CustomerId = 11, NewName = "GAMMA & CO" });
        page.Find(FromField).GetAttribute("value").Should().BeNullOrEmpty();
        page.Find(ToField).GetAttribute("value").Should().BeNullOrEmpty();
    }

    [Fact, Trait("Id", "SD-UT-312"), Trait("Id", "BC-UC-016-T02")]
    public void Merge_AsksWithTheMergeText_AndShowsTheMovedCounts()
    {
        var page = RenderAs("admin");

        Save(page, "ALPHA", "BETA");

        page.WaitForAssertion(() => Message(page).Should().StartWith("고객 ALPHA을(를) BETA(으)로 합쳤습니다.").And.Contain("수주 1건"));
        _confirm.Questions.Should().ContainSingle().Which.Should().Contain("사용 안 함").And.Contain("입금 4건");
        _api.Changes.Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UT-313")]
    public void Declined_ChangesNothing_AndKeepsTheInputs()
    {
        _confirm.Answer = false;
        var page = RenderAs("admin");

        Save(page, "ALPHA", "GAMMA");

        page.WaitForAssertion(() => _confirm.Questions.Should().ContainSingle());
        _api.Changes.Should().BeEmpty();
        page.FindAll("[data-testid=change-customer-name-message]").Should().BeEmpty();
        page.Find(ToField).GetAttribute("value").Should().Be("GAMMA");
    }

    [Theory, Trait("Id", "SD-UT-310")]
    [InlineData(null, "GAMMA", "원 고객 이름")]
    [InlineData("ALPHA", null, "새 고객 이름")]
    public void EmptyName_ShowsRequiredMessage_AndCallsNoApi(string? from, string? to, string label)
    {
        var page = RenderAs("admin");

        Save(page, from, to);

        page.WaitForAssertion(() => Message(page).Should().Be($"{label}을(를) 입력하세요."));
        _api.Previews.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-310")]
    public void UnknownCustomer_ShowsSdE310_AndDoesNotPreview()
    {
        var page = RenderAs("admin");

        // ALPH is part of a customer name but is not one
        Save(page, "ALPH", "GAMMA");

        page.WaitForAssertion(() => Message(page).Should().StartWith("원 고객을 고르고"));
        _api.Previews.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-310"), Trait("Id", "BC-UC-016-T03")]
    public void SameName_TheApiRejects_ShowsSdE310_AndDoesNotAsk()
    {
        _api.PreviewProblem = (HttpStatusCode.UnprocessableEntity, """{"status":422,"code":"SD-E-310","args":["NewName"]}""");
        var page = RenderAs("admin");

        Save(page, "ALPHA", "ALPHA");

        page.WaitForAssertion(() => Message(page).Should().StartWith("원 고객을 고르고"));
        _confirm.Questions.Should().BeEmpty();
        _api.Changes.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-313"), Trait("Id", "BC-UC-016-T04")]
    public void ChangeForbidden_ShowsThePermissionMessage_AndKeepsTheInputs()
    {
        _api.ChangeProblem = (HttpStatusCode.Forbidden, """{"status":403,"code":"Common-E-007","args":[]}""");
        var page = RenderAs("admin");

        Save(page, "ALPHA", "GAMMA");

        page.WaitForAssertion(() => Message(page).Should().StartWith("이 작업을 할 권한이 없습니다."));
        page.Find(FromField).GetAttribute("value").Should().Be("ALPHA");
    }

    [Fact, Trait("Id", "SD-UT-313"), Trait("Id", "BC-UC-016-T04")]
    public void UserWithoutFullAccess_CannotRunIt()
    {
        var page = RenderAs("user");

        page.Find(SaveButton).HasAttribute("disabled").Should().BeTrue();
        page.Find(FromField).HasAttribute("readonly").Should().BeTrue();
        page.Find(ToField).HasAttribute("readonly").Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UT-310")]
    public void Lookup_FillsTheCustomer_AndItsIdIsSent()
    {
        var page = RenderAs("admin");
        page.Find("[data-testid=change-customer-name-header-customer-lookup]").Click();

        page.WaitForAssertion(() => page.LookupRows("change-customer-name-customer-lookup").Should().HaveCount(2));
        page.PickLookupRow<CustomerDto, ChangeCustomerName>("change-customer-name-customer-lookup", 0);
        page.WaitForAssertion(() => page.Find(FromField).GetAttribute("value").Should().Be("ALPHA"));
        page.Find(ToField).Change("GAMMA");
        page.Find(SaveButton).Click();

        page.WaitForAssertion(() => _api.Changes.Should().ContainSingle().Which.CustomerId.Should().Be(11));
    }

    [Fact]
    public void English_ShowsTheEnglishTexts()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");
        page.Find("h1").TextContent.Should().Be("Change Customer Name");

        Save(page, "ALPHA", "GAMMA");

        page.WaitForAssertion(() => Message(page).Should().Be(
            "Customer ALPHA was renamed to GAMMA. Sales orders 1, shipments 2, invoices and Credit Memos 3, receipts 4, opening balances 5"));
    }

    private IRenderedComponent<ChangeCustomerName> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ChangeCustomerName>();
        page.WaitForElement(ToField);
        return page;
    }

    private static void Save(IRenderedComponent<ChangeCustomerName> page, string? from, string? to)
    {
        page.Find(FromField).Change(from);
        page.Find(ToField).Change(to);
        page.Find(SaveButton).Click();
    }

    private static string Message(IRenderedComponent<ChangeCustomerName> page) =>
        page.Find("[data-testid=change-customer-name-message]").TextContent.Trim();

    /// <summary>Customers ALPHA (11) and BETA (12): the new name BETA merges, any other renames.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly CustomerDto Alpha = new(
            Id: 11, CName: "ALPHA", ShipName: "ACME DOCK", Contact: "Kim", Contact2: null, Phone1: "555-0100", Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: "KIM", PriceLevel: "ACME", FreightCharge: "N", BalAmt: 70.5m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", Addr2: null, City: "Springfield", State: "CA",
            Country: "USA", ZipCode: "90001", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA",
            ShipCountry: "USA", ShipZipCode: "90001", ShipPhone: null, ShipFax: null, CreditLimit: 1000m, DcStatus: "A",
            StartDt: new DateOnly(2026, 1, 5), BillingFlow: "SHIP_THEN_BILL", CurrencyCode: "USD", TaxCodeId: 1,
            TaxCode: "ST10", TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

        private static readonly CustomerNameChangeCountsDto Counts = new(1, 2, 3, 4, 5);

        public List<string> Previews { get; } = [];

        public List<ChangeCustomerNameRequest> Changes { get; } = [];

        public (HttpStatusCode Status, string Body)? PreviewProblem { get; set; }

        public (HttpStatusCode Status, string Body)? ChangeProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path == CustomerRoutes.Base)
            {
                var keyword = query["cName"] ?? "";
                var found = new[] { Alpha, Alpha with { Id = 12, CName = "BETA" } }.Where(c => c.CName.Contains(keyword)).ToList();
                return Ok(new CustomerListDto(found, found.Count));
            }
            if (path == $"{CustomerNameChangeRoutes.Base}/{CustomerNameChangeRoutes.Preview}")
            {
                var name = query["newName"]!.Trim().ToUpperInvariant();
                Previews.Add(name);
                return PreviewProblem is { } problem
                    ? Problem(problem)
                    : Ok(new CustomerNameChangePreviewDto(ModeOf(name), name, name == "BETA" ? 12 : null, Counts));
            }
            if (path == CustomerNameChangeRoutes.Base && request.Method == HttpMethod.Post)
            {
                var change = (await request.Content!.ReadFromJsonAsync<ChangeCustomerNameRequest>(cancellationToken))!;
                Changes.Add(change);
                return ChangeProblem is { } problem ? Problem(problem) : Ok(new CustomerNameChangeResultDto(ModeOf(change.NewName!), Counts));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static string ModeOf(string name) => name == "BETA" ? "MERGE" : "RENAME";

        private static HttpResponseMessage Ok<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

        private static HttpResponseMessage Problem((HttpStatusCode Status, string Body) problem) =>
            new(problem.Status) { Content = new StringContent(problem.Body, null, "application/problem+json") };
    }
}
