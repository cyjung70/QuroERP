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
using QuroErp.Contracts.Bc.UserProfiles;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Contracts.Mm.Warehouses;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.UserProfiles;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.UnplannedReceipts;
using QuroErp.Web.Mm.Warehouses;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>
/// Unplanned receipt line upload window /mm/unplanned-receipt-line-upload (MM-UC-024, TASK-MM-036) against a fake API. The company
/// is KR (base KRW, no amount decimals).
/// </summary>
public class UnplannedReceiptLineUploadScreenTests : BunitContext
{
    private const string Screen = "unplanned-receipt-line-upload";
    private const string File = "A100,3,1500\nKIT1,1,0\n";

    private readonly FakeUnplannedReceiptApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public UnplannedReceiptLineUploadScreenTests()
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
        Services.AddHttpClient<UnplannedReceiptApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<WarehouseApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<UserProfileApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "MM-UC-024-T06"), Trait("Rule", "MM-BR-211")]
    public void Open_TakesTheUsersWarehouse_AndOffersNoConsignmentWarehouse()
    {
        var page = RenderAs("admin");

        page.Field($"{Screen}-header-warehouse-code").Value.Should().Be("MAIN");
        page.Field($"{Screen}-header-warehouse-name").Value.Should().Be("Main Store");
        page.Field($"{Screen}-search-warehouse-id").Options.Select(o => o.Code).Should().Equal("1", "3");
        page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be("MAIN");
    }

    [Fact, Trait("Id", "MM-UC-024-T06"), Trait("Rule", "MM-BR-211")]
    public void Open_WithTheHeaderWarehouse_UsesIt()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(UnplannedReceiptLineUpload.PathOf(3));

        var page = RenderAs("admin");

        page.Field($"{Screen}-header-warehouse-code").Value.Should().Be("SUB");
    }

    [Fact, Trait("Id", "MM-UC-024-T01"), Trait("Id", "MM-UT-209"), Trait("Id", "MM-UT-211"), Trait("Rule", "MM-BR-209"), Trait("Rule", "MM-BR-211")]
    public void Save_ReadsTheFile_ShowsTheLinesWithTheHeaderWarehouse_AndHandsThemToTheHost()
    {
        IReadOnlyList<UnplannedReceiptUploadLineDto>? handed = null;
        var page = RenderAs("admin", p => p.Add(x => x.LinesRead, lines => handed = lines));
        Pick(page, File, "lines.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("저장했습니다. 파일에서 2줄을 읽었습니다. 예외 입고를 저장해야 반영됩니다."));
        var upload = _api.Uploads.Should().ContainSingle().Subject;
        (upload.PathAndQuery, upload.Field, upload.FileName, upload.Content)
            .Should().Be(("/api/mm/unplanned-receipts/line-uploads?warehouseId=1", UnplannedReceiptRoutes.LineUploadFormField, "lines.csv", File));
        var rows = page.FindAll($"[data-testid={Screen}-lines] tbody tr");
        rows.Select(r => string.Join('|', r.Children.Select(c => c.TextContent))).Should().Equal(
            "1|A100|APPLE|INVENTORY|EA|3.00|1,500|MAIN", "2|KIT1|GIFT KIT|KIT|EA|1.00|0|MAIN");
        handed.Should().NotBeNull();
        handed!.Select(l => (l.ItemCd, l.UrQty, l.UrAmt, l.WarehouseId)).Should().Equal(("A100", 3m, 1500m, 1L), ("KIT1", 1m, 0m, 1L));
        page.FindAll($"[data-testid={Screen}-errors]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-024-T02"), Trait("Id", "MM-UT-210"), Trait("Rule", "MM-BR-210"), Trait("Rule", "MM-BR-201"), Trait("Rule", "MM-BR-203")]
    public void Save_FileWithErrorRows_ShowsMmE210AndEveryRow_AndAddsNoLine()
    {
        _api.Errors = [new(1, null, "A100,3", "FORMAT"), new(2, "urQty", "x", "QTY"), new(3, "urAmt", "-1", "AMOUNT"), new(4, "itemCd", "SVC1", "NOT_STOCK")];
        IReadOnlyList<UnplannedReceiptUploadLineDto>? handed = null;
        var page = RenderAs("admin", p => p.Add(x => x.LinesRead, lines => handed = lines));
        Pick(page, "A100,3\nA100,x,1\nA100,1,-1\nSVC1,1,1\n", "bad.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일에 쓸 수 없는 줄이 4개 있어 아무 줄도 넣지 않았습니다."));
        page.FindAll($"[data-testid={Screen}-errors] thead th").Select(c => c.TextContent).Should().Equal("줄 번호", "열", "값", "사유");
        page.FindAll($"[data-testid={Screen}-errors] tbody tr").Select(r => string.Join('|', r.Children.Select(c => c.TextContent))).Should().Equal(
            "1||A100,3|열이 품목 코드,수량,금액 3개가 아닙니다", "2|수량|x|수량이 0보다 큰 숫자가 아닙니다",
            "3|금액|-1|금액이 0 이상의 숫자가 아닙니다", "4|품목 코드|SVC1|재고 관리 품목이 아닙니다");
        page.FindAll($"[data-testid={Screen}-lines]").Should().BeEmpty();
        handed.Should().BeNull();
    }

    [Fact, Trait("Id", "MM-UC-024-T03"), Trait("Id", "MM-UT-209"), Trait("Rule", "MM-BR-209")]
    public void Save_NoFileOrOverOneMegabyte_ShowsMmE209_AndIsNotSent()
    {
        var page = RenderAs("admin");

        Save(page);
        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
        Pick(page, new string('A', 1024 * 1024 + 1), "big.csv");
        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
        _api.Uploads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-024-T03"), Trait("Rule", "MM-BR-209")]
    public void Save_FileTheApiRejects_ShowsItsMessage()
    {
        _api.UploadProblem = """{"status":422,"code":"MM-E-209","args":["1048576","1000"]}""";
        var page = RenderAs("admin");
        Pick(page, File, "long.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CannotPickOrReadAFile()
    {
        var page = RenderAs("user");

        page.Find($"[data-testid={Screen}-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll($"[data-testid={Screen}-header-file]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleAndLabels()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin");

        page.Markup.Should().Contain("Upload Unplanned Receipt Lines").And.Contain("Line File (CSV)");
    }

    private IRenderedComponent<UnplannedReceiptLineUpload> RenderAs(
        string role, Action<ComponentParameterCollectionBuilder<UnplannedReceiptLineUpload>>? parameters = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render(parameters ?? (_ => { }));
        page.WaitForAssertion(() => page.Field($"{Screen}-header-warehouse-code").Value.Should().NotBeNullOrEmpty());
        return page;
    }

    private static void Pick(IRenderedComponent<UnplannedReceiptLineUpload> page, string content, string fileName) =>
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(content, fileName, contentType: "text/csv"));

    private static void Save(IRenderedComponent<UnplannedReceiptLineUpload> page) =>
        page.Find($"[data-testid={Screen}-toolbar-save]").Click();

    private static string Message(IRenderedComponent<UnplannedReceiptLineUpload> page) =>
        page.Find($"[data-testid={Screen}-message]").TextContent;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Warehouses MAIN, SUB and the consignment warehouse, the user's warehouse MAIN, and the line upload.</summary>
    private sealed class FakeUnplannedReceiptApi : HttpMessageHandler
    {
        public List<(string PathAndQuery, string? Field, string? FileName, string Content)> Uploads { get; } = [];

        public IReadOnlyList<UnplannedReceiptUploadErrorDto> Errors { get; set; } = [];

        public string? UploadProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR")], [new CountryDecimalDto("KR", "MM", 0)], [new DecimalSettingDto("MM", 2, "HALF_UP")]));
                case "/" + WarehouseRoutes.Options:
                    return Json(new List<WarehouseOptionDto>
                    {
                        new(1, "MAIN", "Main Store", "NORMAL", true), new(2, "CONSIGN", "Consignment", "CONSIGNMENT", true),
                        new(3, "SUB", "Sub Store", "NORMAL", true),
                    });
                case "/" + UserProfileRoutes.Base:
                    return Json(new UserProfileDto("kim", "Kim", null, null, "ko", 1, "MAIN", "Main Store", AuditTimes.Updated));
                case "/" + UnplannedReceiptRoutes.Base + "/" + UnplannedReceiptRoutes.LineUploads when request.Method == HttpMethod.Post:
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
                    return Json(Errors.Count > 0
                        ? new UnplannedReceiptLineUploadResult(Errors.Count, [], Errors, "MM-E-210")
                        : new UnplannedReceiptLineUploadResult(
                            2, [new(1, 11, "A100", "APPLE", "INVENTORY", "EA", 3m, 1500m, 1), new(2, 12, "KIT1", "GIFT KIT", "KIT", "EA", 1m, 0m, 1)], [],
                            null));
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
