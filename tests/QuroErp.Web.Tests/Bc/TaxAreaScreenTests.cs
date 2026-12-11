using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Tax;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>US tax area screen /bc/tax-area (BC-UC-029, TASK-BC-058) against a fake API.</summary>
public class TaxAreaScreenTests : BunitContext
{
    private const string Screen = "tax-area";
    private readonly FakeTaxAreaApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public TaxAreaScreenTests()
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
        Services.AddHttpClient<TaxAreaApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "BC-UC-029-T01"), Trait("Rule", "BC-BR-511")]
    public void New_ShowsTheEntryFrame_WithRequiredFields_AndDisabledDelete()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=tax-area-title] h1").TextContent.Should().Be("세율 지역");
        page.Find("[data-testid=tax-area-doc-no]").TextContent.Should().Be("새 문서");
        foreach (var field in new[] { "tax-area-code", "tax-area-name", "state-code" })
        {
            FieldBox(page, field).ClassList.Should().Contain(["quro-field-input", "quro-field-required"], field)
                .And.NotContain("quro-field-readonly");
        }
        FieldBox(page, "tax-area-name").ClassList.Should().Contain("quro-span-2");
        page.Field("tax-area-header-state-code").Options.Select(o => o.Code.ToUpperInvariant()).Should().Contain(["CA", "NY"]);
        Enabled(page).Should().Contain(["search", "new", "save", "add-row"]);
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("a new area cannot be deleted, and the button stays");
        Lines(page).Headers.Select(h => h.Title).Should().Equal("유효 시작일", "세율 (%)");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("문서 세율은 문서 일자에 유효한 줄");
    }

    [Fact, Trait("Id", "BC-UC-029-T01"), Trait("Rule", "BC-BR-511"), Trait("Rule", "BC-BR-512")]
    public async Task Save_PostsTheHeaderAndRateLines_AndShowsTheCode()
    {
        var page = RenderAs("admin");
        page.Field("tax-area-header-tax-area-code").Change("ca-la");
        page.Field("tax-area-header-tax-area-name").Change("Los Angeles County");
        page.Field("tax-area-header-state-code").Change("CA");
        Button(page, "add-row").Click();
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        (await Lines(page).EditAsync(0, "effectiveFrom", "2026-01-01")).Should().BeTrue();
        (await Lines(page).EditAsync(0, "rate", "9.5")).Should().BeTrue();

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        (request.TaxAreaCode, request.TaxAreaName, request.StateCode, request.UpdatedAt)
            .Should().Be(("CA-LA", "Los Angeles County", "CA", (DateTimeOffset?)null));
        request.Rates.Should().Equal(new SaveTaxAreaRateRow(new DateOnly(2026, 1, 1), 9.5m));
        page.WaitForAssertion(() => page.Find("[data-testid=tax-area-doc-no]").TextContent.Should().Be("CA-LA"));
        page.Find("[data-testid=tax-area-message]").TextContent.Should().Be("저장했습니다.");
    }

    [Fact, Trait("Id", "BC-UC-029-T01"), Trait("Rule", "BC-BR-512")]
    public void Save_WithoutARate_IsStoppedOnScreen()
    {
        var page = RenderAs("admin");
        page.Field("tax-area-header-tax-area-code").Change("CA-LA");
        page.Field("tax-area-header-tax-area-name").Change("Los Angeles County");
        page.Field("tax-area-header-state-code").Change("CA");
        Button(page, "add-row").Click();
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=tax-area-message]").GetAttribute("data-level").Should().Be("error"));
        _api.Saved.Should().BeEmpty("the start date and the rate are required");
    }

    [Fact, Trait("Id", "BC-UC-029-T01"), Trait("Rule", "BC-BR-512")]
    public async Task SameStartDate_TheServerRejection_IsShownInTheMessageLine()
    {
        _api.Reject = true;
        var page = Open();

        Button(page, "add-row").Click();
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(3));
        // Add Row puts the line below the selected one; the new line is the one without a start date
        var row = Lines(page).Column("effectiveFrom").ToList().IndexOf("");
        (await Lines(page).EditAsync(row, "effectiveFrom", "2026-01-01")).Should().BeTrue();
        (await Lines(page).EditAsync(row, "rate", "10")).Should().BeTrue();
        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=tax-area-message]").TextContent
            .Should().Contain("세율 지역 'CA-LA'의 2026-01-01 세율 줄이 올바르지 않습니다."));
    }

    [Fact, Trait("Id", "BC-UC-029-T02"), Trait("Rule", "BC-BR-512")]
    public void Opened_ShowsTheLinesInStartDateOrder_AndDeletedLinesAreLeftOut()
    {
        var page = Open();
        var lines = Lines(page);

        lines.Column("effectiveFrom").Should().HaveCount(2);
        Frame(page).Lines.RowKeys.Select(Frame(page).Lines.GetItem).Select(l => l.EffectiveFrom)
            .Should().Equal(new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1));
        lines.Text(0, "rate").Should().Be("9.5000");
        Enabled(page).Should().Contain(["save", "delete"]);
        page.Find("[data-testid=tax-area-audit]").TextContent.Should().NotBeEmpty();

        lines.Select(0);
        Button(page, "mark-delete").Click();
        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        _api.Saved[0].Rates.Should().Equal(new SaveTaxAreaRateRow(new DateOnly(2026, 1, 1), 9.75m));
        _api.Saved[0].UpdatedAt.Should().Be(AuditTimes.Updated);
        _api.Puts.Should().Be(1);
    }

    [Fact, Trait("Id", "BC-UC-029-T01")]
    public void Delete_SendsTheUpdateTime_AndStartsANewArea()
    {
        var page = Open();

        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deletes.Should().ContainSingle().Which.Should().Contain("updatedAt="));
        page.WaitForAssertion(() => page.Find("[data-testid=tax-area-doc-no]").TextContent.Should().Be("새 문서"));
    }

    [Fact, Trait("Id", "BC-UC-029-T01")]
    public void Find_SendsTheKeywordAndState()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows("tax-area-find").Should().ContainSingle());

        page.Find("[data-testid=tax-area-find-keyword]").Change("angeles");
        page.Field("tax-area-find-state").Change("CA");
        page.Find("form.quro-search").Submit();

        page.WaitForAssertion(() => _api.Searches[^1].Should().Contain("keyword=angeles").And.Contain("stateCode=CA"));
        page.LookupRows("tax-area-find")[0].TextContent.Should().Contain("CA-LA").And.Contain("9.7500");
    }

    [Fact, Trait("Id", "BC-UT-507"), Trait("Rule", "BC-BR-507"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFind_AndButtonsStayDisabled()
    {
        var page = RenderAs("user");

        Button(page, "save").HasAttribute("disabled").Should().BeTrue();
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue();
        Button(page, "search").HasAttribute("disabled").Should().BeFalse();
        page.Field("tax-area-header-tax-area-code").IsReadOnly.Should().BeTrue();
        FieldBox(page, "tax-area-code").ClassList.Should().Contain("quro-field-readonly");
    }

    [Fact, Trait("Id", "BC-UC-029-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=tax-area-title] h1").TextContent.Should().Be("Tax Areas");
        page.Find("[data-testid=tax-area-header]").TextContent.Should().Contain("Tax Area Code").And.Contain("Tax Area Name")
            .And.Contain("State");
        Button(page, "delete").TextContent.Should().Contain("Delete Tax Area");
        Lines(page).Headers.Select(h => h.Title).Should().Equal("Effective From", "Rate (%)");
    }

    private IRenderedComponent<TaxArea> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<TaxArea>();
        page.WaitForElement("[data-testid=tax-area-header-tax-area-code]");
        return page;
    }

    // Opens CA-LA from the find dialog
    private IRenderedComponent<TaxArea> Open()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows("tax-area-find").Should().ContainSingle());
        page.PickLookupRow<TaxAreaHeader, TaxArea>("tax-area-find", 0);
        page.WaitForAssertion(() => page.Find("[data-testid=tax-area-doc-no]").TextContent.Should().Be("CA-LA"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static AngleSharp.Dom.IElement FieldBox(IRenderedComponent<TaxArea> page, string prop) =>
        page.Find($"[data-testid=tax-area-header-{prop}]").Closest(".quro-field")!;

    private static DataGridPage<TaxAreaLine> Lines(IRenderedComponent<TaxArea> page) =>
        page.DataGrid<TaxAreaLine, TaxArea>("tax-area-line");

    private static QuroHeaderDetail<TaxAreaHeader, TaxAreaLine> Frame(IRenderedComponent<TaxArea> page) =>
        page.FindComponent<QuroHeaderDetail<TaxAreaHeader, TaxAreaLine>>().Instance;

    private static readonly string[] LineCommands = ["add-row", "mark-delete", "restore-row"];

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<TaxArea> page, string action) =>
        page.Find($"[data-testid={Screen}-{(LineCommands.Contains(action) ? "line" : "toolbar")}-{action}]");

    private static IReadOnlyList<string> Enabled(IRenderedComponent<TaxArea> page) =>
        [.. page.FindAll("[role=toolbar] button:not([disabled])")
            .Select(b => b.GetAttribute("data-testid")!.Replace($"{Screen}-toolbar-", "").Replace($"{Screen}-line-", ""))];

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    // CA-LA with two rate lines, sent out of start date order
    private static TaxAreaDto Area() => new(
        51, "CA-LA", "Los Angeles County", "CA",
        [new TaxAreaRateDto(new DateOnly(2026, 1, 1), 9.75m), new TaxAreaRateDto(new DateOnly(2025, 1, 1), 9.5m)], AuditTimes.Updated);

    /// <summary>Tax area and code API.</summary>
    private sealed class FakeTaxAreaApi : HttpMessageHandler
    {
        public List<string> Searches { get; } = [];

        public List<SaveTaxAreaRequest> Saved { get; } = [];

        public List<string> Deletes { get; } = [];

        public int Puts { get; private set; }

        /// <summary>Answers a save with 422 BC-E-512 for a start date twice.</summary>
        public bool Reject { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var area = Area();
            switch (path)
            {
                case "/" + CodeRoutes.Base + "/STATE":
                    return Json(new List<CodeItemDto> { new("CA", "California"), new("NY", "New York") });
                case "/" + TaxAreaRoutes.Base when request.Method == HttpMethod.Get:
                    Searches.Add(request.RequestUri.Query);
                    return Json(new List<TaxAreaSummaryDto> { new(area.Id, area.TaxAreaCode, area.TaxAreaName, area.StateCode, new DateOnly(2026, 1, 1), 9.75m) });
                case "/" + TaxAreaRoutes.Base when request.Method == HttpMethod.Post:
                case "/api/bc/tax-areas/51" when request.Method == HttpMethod.Put:
                    var saved = (await request.Content!.ReadFromJsonAsync<SaveTaxAreaRequest>(cancellationToken))!;
                    if (Reject)
                    {
                        return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                        {
                            Content = new StringContent("""{"status":422,"code":"BC-E-512","args":["CA-LA","2026-01-01"]}""", null,
                                "application/problem+json"),
                        };
                    }
                    Saved.Add(saved);
                    Puts += request.Method == HttpMethod.Put ? 1 : 0;
                    return Json(area with
                    {
                        TaxAreaCode = saved.TaxAreaCode!,
                        TaxAreaName = saved.TaxAreaName!,
                        StateCode = saved.StateCode!,
                        Rates = [.. saved.Rates!.Select(r => new TaxAreaRateDto(r.EffectiveFrom!.Value, r.Rate!.Value))],
                    });
                case "/api/bc/tax-areas/51" when request.Method == HttpMethod.Delete:
                    Deletes.Add(request.RequestUri.Query);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/bc/tax-areas/51":
                    return Json(area);
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
