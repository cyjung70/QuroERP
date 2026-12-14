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
/// Sales order barcode upload window /sd/sales-order-barcode-upload (SD-UC-045, TASK-SD-056) against a fake API. The company is US
/// (base USD, 2 qty and price decimals).
/// </summary>
public class SalesOrderBarcodeUploadScreenTests : BunitContext
{
    private const string Screen = "sales-order-barcode-upload";
    private const string File = "0123456789012,3\n0999999999990,.\n0222222222220,1.5\n";

    private readonly FakeApi _api = new();
    private readonly BunitAuthorizationContext _auth;

    public SalesOrderBarcodeUploadScreenTests()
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

    [Fact, Trait("Id", "SD-UT-021"), Trait("Rule", "SD-BR-021")]
    public void Open_WithTheOrdersCustomer_ShowsIt_AndOffersTheFile()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(SalesOrderBarcodeUpload.PathOf(801));

        var page = RenderAs("admin");

        page.WaitForAssertion(() => page.Field($"{Screen}-header-cname").Value.Should().Be("ACME"));
        page.Find($"[data-testid={Screen}-doc-no]").TextContent.Should().Be("ACME");
        page.FindAll($"[data-testid={Screen}-header-file]").Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UT-021"), Trait("Rule", "SD-BR-021")]
    public void Open_WithoutACustomer_OffersNoFile_UntilOneIsPicked()
    {
        var page = RenderAs("admin");
        page.FindAll($"[data-testid={Screen}-header-file]").Should().BeEmpty();

        page.Find($"[data-testid={Screen}-search-customer-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows($"{Screen}-search-customer-dialog").Should().NotBeEmpty());
        page.PickLookupRow<CustomerDto, SalesOrderBarcodeUpload>($"{Screen}-search-customer-dialog", 0);
        page.Find($"[data-testid={Screen}-toolbar-search]").Click();

        page.WaitForAssertion(() => page.Field($"{Screen}-header-cname").Value.Should().Be("ACME"));
        page.FindAll($"[data-testid={Screen}-header-file]").Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UC-045-T01"), Trait("Id", "SD-UC-045-T04"), Trait("Id", "SD-UT-022"), Trait("Id", "SD-UT-020"),
     Trait("Rule", "SD-BR-022"), Trait("Rule", "SD-BR-020"), Trait("Rule", "MM-BR-817")]
    public void Save_ReadsTheBarcodeFile_ShowsTheLinesWithTheCustomersPrice_AndHandsThemToTheHost()
    {
        IReadOnlyList<SalesOrderLineDefaultsDto>? handed = null;
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 801L).Add(x => x.LinesRead, lines => handed = lines));
        Pick(page, File, "barcodes.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("저장했습니다. 파일에서 2줄을 읽었습니다. 수주를 저장해야 반영됩니다."));
        var upload = _api.Uploads.Should().ContainSingle().Subject;
        (upload.PathAndQuery, upload.Field, upload.FileName, upload.Content)
            .Should().Be(("/api/sd/sales-orders/barcode-uploads?customerId=801", SalesOrderRoutes.LineFileFormField, "barcodes.csv", File));
        page.FindAll($"[data-testid={Screen}-lines] tbody tr").Select(r => string.Join('|', r.Children.Select(c => c.TextContent)))
            .Should().Equal("1|A100|APPLE|EA|3.00|12.50", "2|B200|BANANA|BOX|1.50|8.00");
        handed.Should().NotBeNull();
        handed!.Select(l => (l.ItemCd, l.SoQty, l.SoPrc)).Should().Equal(("A100", 3m, 12.5m), ("B200", 1.5m, 8m));
        page.FindAll($"[data-testid={Screen}-errors]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-045-T02"), Trait("Id", "SD-UC-045-T03"), Trait("Id", "SD-UT-019"), Trait("Id", "SD-UT-018"),
     Trait("Rule", "SD-BR-019"), Trait("Rule", "SD-BR-018")]
    public void Save_FileWithErrorRows_ShowsSdE019AndEveryRow_AndAddsNoLine()
    {
        _api.Errors = [new(1, "0123456789012", "FORMAT"), new(2, "0123456789012,x", "QTY"), new(3, "0000000000000,1", "NOT_FOUND"),
            new(4, "0333333333330,1", "NOT_IN_USE")];
        IReadOnlyList<SalesOrderLineDefaultsDto>? handed = null;
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 801L).Add(x => x.LinesRead, lines => handed = lines));
        Pick(page, "0123456789012\n0123456789012,x\n0000000000000,1\n0333333333330,1\n", "bad.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("파일에 쓸 수 없는 줄이 4개 있어 아무 줄도 넣지 않았습니다."));
        page.FindAll($"[data-testid={Screen}-errors] tbody tr").Select(r => r.Children[2].TextContent).Should().Equal(
            "열이 바코드,수량 2개가 아닙니다", "수량이 0보다 큰 숫자가 아닙니다", "이 바코드의 품목이 없습니다", "사용하지 않는 품목입니다");
        page.FindAll($"[data-testid={Screen}-lines]").Should().BeEmpty();
        handed.Should().BeNull();
    }

    [Fact, Trait("Id", "SD-UT-017"), Trait("Rule", "SD-BR-017")]
    public void Save_NoFileOrOverOneMegabyte_ShowsSdE017_AndIsNotSent()
    {
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 801L));

        Save(page);
        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
        Pick(page, new string('0', 1024 * 1024 + 1), "big.csv");
        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
        _api.Uploads.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-017"), Trait("Rule", "SD-BR-017")]
    public void Save_FileTheApiRejects_ShowsItsMessage()
    {
        _api.UploadProblem = """{"status":422,"code":"SD-E-017","args":["1048576","1000"]}""";
        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 801L));
        Pick(page, File, "long.csv");

        Save(page);

        page.WaitForAssertion(() => Message(page).Should().Be("줄 파일은 1048576바이트, 1000줄 이하여야 합니다."));
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CannotPickOrReadAFile()
    {
        var page = RenderAs("user", p => p.Add(x => x.HeaderCustomerId, 801L));

        page.WaitForAssertion(() => page.Field($"{Screen}-header-cname").Value.Should().Be("ACME"));
        page.Find($"[data-testid={Screen}-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll($"[data-testid={Screen}-header-file]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheEnglishTitleAndLabels()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = RenderAs("admin", p => p.Add(x => x.HeaderCustomerId, 801L));

        page.WaitForAssertion(() => page.Markup.Should().Contain("Upload Sales Order Barcode File").And.Contain("Barcode File (CSV)"));
    }

    private IRenderedComponent<SalesOrderBarcodeUpload> RenderAs(
        string role, Action<ComponentParameterCollectionBuilder<SalesOrderBarcodeUpload>>? parameters = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render(parameters ?? (_ => { }));
        page.WaitForAssertion(() => page.FindAll($"[data-testid={Screen}-toolbar-save]").Should().NotBeEmpty());
        return page;
    }

    private static void Pick(IRenderedComponent<SalesOrderBarcodeUpload> page, string content, string fileName)
    {
        page.WaitForAssertion(() => page.FindAll($"[data-testid={Screen}-header-file]").Should().NotBeEmpty());
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(content, fileName, contentType: "text/csv"));
    }

    private static void Save(IRenderedComponent<SalesOrderBarcodeUpload> page) =>
        page.Find($"[data-testid={Screen}-toolbar-save]").Click();

    private static string Message(IRenderedComponent<SalesOrderBarcodeUpload> page) =>
        page.Find($"[data-testid={Screen}-message]").TextContent;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>Customer ACME (801) and the barcode upload: A100 at the customer's 12.50 and B200 at 8.00.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private static readonly CustomerDto Acme = new(
            Id: 801, CName: "ACME", ShipName: "ACME DOCK", Contact: "Kim", Contact2: null, Phone1: "555-0100", Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: "KIM", PriceLevel: "ACME", FreightCharge: "N", BalAmt: 0m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", Addr2: null, City: "Springfield", State: "CA",
            Country: "USA", ZipCode: "90001", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA",
            ShipCountry: "USA", ShipZipCode: "90001", ShipPhone: null, ShipFax: null, CreditLimit: 1000m, DcStatus: "A",
            StartDt: new DateOnly(2026, 1, 5), BillingFlow: "SHIP_THEN_BILL", CurrencyCode: "USD", TaxCodeId: 1,
            TaxCode: "ST10", TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

        public List<(string PathAndQuery, string? Field, string? FileName, string Content)> Uploads { get; } = [];

        public IReadOnlyList<SalesOrderLineFileErrorDto> Errors { get; set; } = [];

        public string? UploadProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                        [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto("US", "SD", 2)], [new DecimalSettingDto("SD", 2, "HALF_UP")]));
                case "/" + CustomerRoutes.Base:
                    return Json(new CustomerListDto([Acme], 1));
                case "/" + CustomerRoutes.Base + "/801":
                    return Json(Acme);
                case "/" + SalesOrderRoutes.Base + "/" + SalesOrderRoutes.BarcodeUploads when request.Method == HttpMethod.Post:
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
                        ? new SalesOrderLineFileResult([], Errors)
                        : new SalesOrderLineFileResult(
                        [
                            new(11, "A100", "APPLE", "EA", 3m, 12.5m, 15m, "A", -5m, 1, null),
                            new(12, "B200", "BANANA", "BOX", 1.5m, 8m, null, null, 0m, 1, null),
                        ], []));
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
