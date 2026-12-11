using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Sd.SalesOrders;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>
/// Sales order line upload window /sd/sales-order-line-upload (SD-UC-044, TASK-SD-054) against a fake API. The company is KR (base
/// KRW, no price or amount decimals, qty 2 decimals).
/// </summary>
public class SalesOrderLineUploadScreenTests : BunitContext
{
    private const string Screen = "sales-order-line-upload";
    private const string File = "A100,3\nB200,.\n\nC300,2\n";

    private readonly FakeSalesOrderApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesOrderLineUploadScreenTests()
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
        Services.AddHttpClient<SalesOrderApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UC-044-T01"), Trait("Rule", "SD-BR-021")]
    public void Open_WithTheOrdersCustomer_ShowsIt()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(SalesOrderLineUpload.PathOf(7));

        var page = RenderAs("admin");

        page.Field($"{Screen}-header-c-name").Value.Should().Be("ACME");
        page.Field($"{Screen}-header-ship-name").Value.Should().Be("Acme Store");
        page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be("ACME");
        page.FindAll($"[data-testid={Screen}-header-file]").Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UC-044-T01"), Trait("Id", "SD-UC-044-T06"), Trait("Id", "SD-UT-020"), Trait("Rule", "SD-BR-017"),
     Trait("Rule", "SD-BR-020"), Trait("Rule", "SD-BR-021"), Trait("Rule", "SD-BR-401")]
    public void Save_ReadsTheFile_ShowsTheCustomerPriceAndAmount_AndHandsTheLinesToTheHost()
    {
        IReadOnlyList<SalesOrderUploadLineDto>? handed = null;
        var page = RenderAs("admin", p => p
            .Add(x => x.HeaderCustomerId, 7L)
            .Add(x => x.ShipState, "CA")
            .Add(x => x.SoDt, new DateOnly(2026, 12, 10))
            .Add(x => x.LinesRead, lines => handed = lines));
        Pick(page, File, "lines.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be(
            "저장했습니다. 파일에서 2줄을 읽었습니다. 수주 그리드 끝에 추가되며, 수주를 저장해야 반영됩니다."));
        var upload = _api.Uploads.Should().ContainSingle().Subject;
        (upload.PathAndQuery, upload.Field, upload.FileName, upload.Content).Should().Be((
            "/api/sd/sales-orders/line-uploads?customerId=7&shipState=CA&soDt=2026-12-10", SalesOrderRoutes.LineFileFormField,
            "lines.csv", File));
        var rows = page.FindAll($"[data-testid={Screen}-lines] tbody tr");
        rows.Select(r => string.Join('|', r.Children.Select(c => c.TextContent))).Should().Equal(
            "1|A100|APPLE|EA|3.00|1,500|4,500|", "4|C300|CHERRY|BOX|2.00|800|1,600|");
        handed.Should().NotBeNull();
        handed!.Select(l => (l.ItemCd, l.SoQty, l.SoPrc, l.SoAmt)).Should().Equal(("A100", 3m, 1500m, 4500m), ("C300", 2m, 800m, 1600m));
        page.FindAll($"[data-testid={Screen}-errors]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-044-T02"), Trait("Id", "SD-UT-018"), Trait("Id", "SD-UT-019"), Trait("Rule", "SD-BR-018"),
     Trait("Rule", "SD-BR-019")]
    public void Save_FileWithErrorRows_ShowsSdE019AndEveryRow_AndAddsNoLine()
    {
        _api.Errors = [new(1, "A100", "FORMAT"), new(2, "B200,x", "QTY"), new(3, "ZZZ", "NOT_FOUND"), new(4, "OLD1", "NOT_IN_USE")];
        IReadOnlyList<SalesOrderUploadLineDto>? handed = null;
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 7L).Add(x => x.LinesRead, lines => handed = lines));
        Pick(page, "A100\nB200,x\nZZZ,1\nOLD1,1\n", "bad.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("파일에 쓸 수 없는 줄이 4개 있어 아무 줄도 넣지 않았습니다."));
        page.FindAll($"[data-testid={Screen}-errors] tbody tr").Select(r => string.Join('|', r.Children.Select(c => c.TextContent)))
            .Should().Equal(
                "1|A100|열이 품목 코드,수량 2개가 아닙니다", "2|B200,x|수량이 0보다 큰 숫자가 아닙니다", "3|ZZZ|품목이 없습니다",
                "4|OLD1|사용하지 않는 품목입니다");
        page.FindAll($"[data-testid={Screen}-lines]").Should().BeEmpty();
        handed.Should().BeNull();
    }

    [Fact, Trait("Id", "SD-UC-044-T05"), Trait("Id", "SD-UT-017"), Trait("Rule", "SD-BR-017")]
    public void Save_NoFileOrOverOneMegabyte_ShowsSdE017_AndIsNotSent()
    {
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 7L));

        Save(page);
        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
        Pick(page, new string('A', 1024 * 1024 + 1), "big.csv");
        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
        _api.Uploads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-044-T05"), Trait("Rule", "SD-BR-017")]
    public void Save_FileTheApiRejects_ShowsItsMessage()
    {
        _api.UploadProblem = """{"status":422,"code":"SD-E-017","args":["1048576","1000"]}""";
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 7L));
        Pick(page, File, "long.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
    }

    [Fact, Trait("Id", "SD-UC-044-T08")]
    public void Save_ScriptOrSqlValues_AreShownAsText()
    {
        _api.Errors = [new(1, "<script>alert(1)</script>,1", "NOT_FOUND"), new(2, "A100';DROP TABLE x;--,1", "NOT_FOUND")];
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 7L));
        Pick(page, "<script>alert(1)</script>,1\nA100';DROP TABLE x;--,1\n", "odd.csv");

        Save(page);

        page.WaitForAssertion(() => page.FindAll($"[data-testid={Screen}-errors] tbody tr").Should().HaveCount(2));
        page.FindAll($"[data-testid={Screen}-errors] tbody tr").Select(r => r.Children[1].TextContent)
            .Should().Equal("<script>alert(1)</script>,1", "A100';DROP TABLE x;--,1");
        page.FindAll($"[data-testid={Screen}-errors] script").Should().BeEmpty();
    }

    [Fact, Trait("Rule", "SD-BR-021")]
    public void Search_TheCustomerByName_LoadsIt()
    {
        var page = RenderWithRole("admin", _ => { });
        page.FindAll($"[data-testid={Screen}-header-file]").Should().BeEmpty();

        page.Find($"[data-testid={Screen}-search-customer-id]").Change("acme");
        page.Find($"[data-testid={Screen}-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Field($"{Screen}-header-c-name").Value.Should().Be("ACME"));
        page.FindAll($"[data-testid={Screen}-header-file]").Should().ContainSingle();
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CannotPickOrReadAFile()
    {
        var page = RenderAs("user", p => p.Add(x => x.HeaderCustomerId, 7L));

        page.Find($"[data-testid={Screen}-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll($"[data-testid={Screen}-header-file]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleAndLabels()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 7L));

        page.Markup.Should().Contain("Upload Sales Order Lines").And.Contain("Line File (CSV)").And.Contain("Customer Name");
    }

    private IRenderedComponent<SalesOrderLineUpload> RenderAs(
        string role, Action<ComponentParameterCollectionBuilder<SalesOrderLineUpload>>? parameters = null)
    {
        var page = RenderWithRole(role, parameters ?? (_ => { }));
        page.WaitForAssertion(() => page.Field($"{Screen}-header-c-name").Value.Should().NotBeNullOrEmpty());
        return page;
    }

    private IRenderedComponent<SalesOrderLineUpload> RenderWithRole(
        string role, Action<ComponentParameterCollectionBuilder<SalesOrderLineUpload>> parameters)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        return Render(parameters);
    }

    private static void Pick(IRenderedComponent<SalesOrderLineUpload> page, string content, string fileName) =>
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(content, fileName, contentType: "text/csv"));

    private static void Save(IRenderedComponent<SalesOrderLineUpload> page) =>
        page.Find($"[data-testid={Screen}-toolbar-save]").Click();

    private static string Message(IRenderedComponent<SalesOrderLineUpload> page) =>
        page.Find($"[data-testid={Screen}-message]").TextContent;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>The KR company, the customer ACME (id 7) and the line upload.</summary>
    private sealed class FakeSalesOrderApi : HttpMessageHandler
    {
        private const string Customer = """{"id":7,"cName":"ACME","shipName":"Acme Store","currencyCode":null}""";

        public List<(string PathAndQuery, string? Field, string? FileName, string Content)> Uploads { get; } = [];

        public IReadOnlyList<SalesOrderLineFileErrorDto> Errors { get; set; } = [];

        public string? UploadProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR")], [new CountryDecimalDto("KR", "SD", 0)], [new DecimalSettingDto("SD", 2, "HALF_UP")]));
                case "/" + CustomerRoutes.Base + "/7":
                    return Raw(Customer);
                case "/" + CustomerRoutes.Base when request.RequestUri.Query.Contains("cName=acme", StringComparison.OrdinalIgnoreCase):
                    return Raw($$"""{"items":[{{Customer}}],"total":1}""");
                case "/" + SalesOrderRoutes.Base + "/" + SalesOrderRoutes.LineUploads when request.Method == HttpMethod.Post:
                    var file = ((MultipartFormDataContent)request.Content!).Single();
                    var disposition = file.Headers.ContentDisposition!;
                    Uploads.Add((request.RequestUri.PathAndQuery, disposition.Name?.Trim('"'), disposition.FileName?.Trim('"'),
                        Encoding.UTF8.GetString(await file.ReadAsByteArrayAsync(cancellationToken))));
                    if (UploadProblem is not null)
                    {
                        return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                        {
                            Content = new StringContent(UploadProblem, null, "application/problem+json"),
                        };
                    }
                    // SD-BR-018: the "." row and the empty row were skipped; the price is the customer's (SD-BR-401)
                    return Json(Errors.Count > 0
                        ? new SalesOrderLineUploadResult([], Errors)
                        : new SalesOrderLineUploadResult(
                            [
                                new(1, 11, "A100", "APPLE", "EA", 3m, 1500m, 4500m, 1600m, null, 0m, null, null),
                                new(4, 13, "C300", "CHERRY", "BOX", 2m, 800m, 1600m, 800m, null, 0m, null, null),
                            ], []));
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

        private static HttpResponseMessage Raw(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}
