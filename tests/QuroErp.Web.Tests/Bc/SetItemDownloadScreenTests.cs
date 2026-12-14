using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.SetItems;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.SetItems;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Set item download screen /bc/set-item-download (BC-UC-018, TASK-BC-036) against a fake set item API.</summary>
public class SetItemDownloadScreenTests : BunitContext
{
    private const string Rows = "/api/bc/set-items/components";

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public SetItemDownloadScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(new FakeConfirm());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<SetItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact]
    public void Open_ShowsTheSpecColumns_AndReadsNothingYet()
    {
        var page = RenderPage();

        Grid(page).Headers.Select(h => h.Title).Should().Equal("세트", "순번", "품목", "품명", "단위", "수량");
        page.Find("[data-testid=set-item-download-search-item-cd]").GetAttribute("aria-required").Should().NotBe("true");
        page.FindAll("[data-testid=set-item-download-message]").Should().BeEmpty();
        _api.Queries.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510"), Trait("Id", "BC-UC-018-T01")]
    public void Search_SendsTheSetCodeInUpperCase_AndShowsTheRows_WithTheSdQtyDecimals()
    {
        var page = RenderPage();

        Search(page, "kit");

        page.WaitForAssertion(() => Grid(page).Column("setItemCd").Should().Equal("KIT01", "KIT01", "KIT02"));
        Grid(page).Column("seq").Should().Equal("1", "2", "1");
        Grid(page).Column("itemCd").Should().Equal("BOLT", "NUT", "BOLT");
        Grid(page).Column("itemName").Should().Equal("Bolt", "Nut", "Bolt");
        Grid(page).Column("unit").Should().Equal("EA", "", "EA");
        Grid(page).Column("qty").Should().Equal("2.00", "1.50", "1.00");
        _api.Queries.Should().Equal(Rows + "?page=1&size=100&itemCd=KIT");
        page.Find("[data-testid=set-item-download-count-rows]").TextContent.Should().Be("3건");
    }

    [Fact, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public void Search_OfMoreRowsThanAPage_ReadsTheNextPages_AndCountsAllRows()
    {
        _api.Data = [.. Enumerable.Range(1, 150).Select(i => new SetComponentListRowDto("KIT01", i, $"C{i:000}", null, "EA", 1m))];
        var page = RenderPage();

        Search(page, null);

        page.WaitForAssertion(() => _api.Queries.Should().Equal(Rows + "?page=1&size=100", Rows + "?page=2&size=100"));
        // The grid draws only the rows in view
        page.WaitForAssertion(() => Grid(page).Column("itemCd").Should().NotBeEmpty().And.BeInAscendingOrder());
        page.Find("[data-testid=set-item-download-count-rows]").TextContent.Should().Be("150건");
    }

    [Fact, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public void SearchAgain_ShowsWhatTheServerHasNow()
    {
        var page = RenderPage();
        Search(page, "KIT");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));
        _api.Data = [new("KIT01", 1, "BOLT", "Bolt", "EA", 7m)];

        page.Find("[data-testid=set-item-download-toolbar-search]").Click();

        page.WaitForAssertion(() => Grid(page).Column("qty").Should().Equal("7.00"));
        page.Find("[data-testid=set-item-download-count-rows]").TextContent.Should().Be("1건");
    }

    [Fact]
    public void Search_WithoutAMatch_SaysThereIsNoData_AndAnotherSearchShowsRowsAgain()
    {
        var page = RenderPage();

        Search(page, "NOPE");
        page.WaitForAssertion(() => page.Find("[data-testid=set-item-download-message]").GetAttribute("data-level").Should().Be("info"));
        Grid(page).Rows.Should().BeEmpty();

        Search(page, "KIT02");
        page.WaitForAssertion(() => Grid(page).Column("setItemCd").Should().Equal("KIT02"));
        page.FindAll("[data-testid=set-item-download-message]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-018-T05"), Trait("Rule", "BC-BR-214")]
    public void Search_WithoutTheMenu_ShowsNoPermission_InsteadOfBreakingTheScreen()
    {
        _api.Forbidden = true;
        var page = RenderPage();

        Search(page, "KIT");

        page.WaitForAssertion(() => page.Find("[data-testid=set-item-download-message]").GetAttribute("data-level").Should().Be("error"));
        Grid(page).Rows.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-018-T04"), Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public void Excel_AsksTheServer_WithTheConditionOfTheShownRows()
    {
        var page = RenderPage();
        Search(page, "KIT01");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        page.Field("set-item-download-search-item-cd").Change("KIT02");

        page.Find("[data-testid=set-item-download-toolbar-export]").Click();

        page.WaitForAssertion(() => _api.Files.Should().Equal(Rows + ".xlsx?itemCd=KIT01"));
    }

    [Fact]
    public void ResetSearch_ClearsTheSetCode()
    {
        var page = RenderPage();
        page.Field("set-item-download-search-item-cd").Change("KIT02");

        page.Find("[data-testid=set-item-download-search-reset]").Click();

        Search(page, null);
        page.WaitForAssertion(() => _api.Queries.Should().Equal(Rows + "?page=1&size=100"));
    }

    [Fact]
    public void TheScreenIsReadOnly()
    {
        var page = RenderPage();
        Search(page, "KIT");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(3));

        foreach (var command in new[] { "new", "save", "add-row", "mark-delete", "restore-row" })
        {
            page.FindAll($"[data-testid=set-item-download-toolbar-{command}]").Should().BeEmpty();
        }
        Grid(page).IsReadOnly(0, "qty").Should().BeTrue();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderPage();

        Grid(page).Headers.Select(h => h.Title).Should().Equal("Set", "Seq", "Item", "Item Name", "Unit", "Qty");
        page.Markup.Should().Contain("Set Item Download").And.Contain("Set Code");
    }

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<SetItemDownload> RenderPage()
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-user", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "user", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles("user");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<SetItemDownload>();
        page.WaitForElement("[data-testid=set-item-download-search-item-cd]");
        return page;
    }

    private static void Search(IRenderedComponent<SetItemDownload> page, string? setCd)
    {
        if (setCd is not null)
        {
            page.Field("set-item-download-search-item-cd").Change(setCd);
        }
        page.Find("[data-testid=set-item-download-toolbar-search]").Click();
    }

    private static DataGridPage<SetItemDownloadRow> Grid(IRenderedComponent<SetItemDownload> page) =>
        page.DataGrid<SetItemDownloadRow, SetItemDownload>("set-item-download-grid");

    /// <summary>SD quantities with 2 decimals; answers pages of <see cref="Data"/> as the API does.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public List<string> Files { get; } = [];

        public bool Forbidden { get; set; }

        public IReadOnlyList<SetComponentListRowDto> Data { get; set; } =
        [
            new("KIT01", 1, "BOLT", "Bolt", "EA", 2m), new("KIT01", 2, "NUT", "Nut", null, 1.5m), new("KIT02", 1, "BOLT", "Bolt", "EA", 1m),
        ];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/" + LocalizationRoutes.Base)
            {
                return Task.FromResult(Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                    [new CurrencyDto("USD", "US Dollar", 2, "US")], [], [new DecimalSettingDto("SD", 2, "HALF_UP")])));
            }
            if (uri.AbsolutePath == Rows + ".xlsx")
            {
                Files.Add(uri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
            }
            if (uri.AbsolutePath != Rows)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            Queries.Add(uri.PathAndQuery);
            if (Forbidden)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("""{"status":403,"code":"Common-E-007"}""", System.Text.Encoding.UTF8, "application/problem+json"),
                });
            }
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            var (page, size) = (int.Parse(query["page"]!, CultureInfo.InvariantCulture), int.Parse(query["size"]!, CultureInfo.InvariantCulture));
            var rows = Data.Where(r => r.SetItemCd.StartsWith(query["itemCd"] ?? "", StringComparison.Ordinal)).ToList();
            return Task.FromResult(Json(new SetComponentListDto([.. rows.Skip((page - 1) * size).Take(size)], rows.Count)));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
