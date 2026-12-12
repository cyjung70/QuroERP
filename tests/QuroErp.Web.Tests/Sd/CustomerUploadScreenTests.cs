using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Customer upload screen /sd/customer-upload (SD-UC-048, TASK-SD-060) against a fake API.</summary>
public class CustomerUploadScreenTests : BunitContext
{
    private const string Screen = "customer-upload";
    private const string GoodFile = "cName,phone1,rep,zipCode\nALPHA,214-555-0100,KIM,75001\nBETA,214-555-0101,KIM,75002\n";
    private const string BadFile = "cName,phone1,rep,zipCode\nALPHA,214-555-0100,KIM,75001\nALPHA,214-555-0101,NOBODY,75002\n";
    private const string NoZipFile = "cName,phone1,rep\nALPHA,214-555-0100,KIM\n";

    private readonly FakeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public CustomerUploadScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(Configure);
        Services.AddHttpClient<CustomerUploadApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "SD-UC-048-T02"), Trait("Id", "SD-UC-048-T03"), Trait("Rule", "SD-BR-316"), Trait("Rule", "SD-BR-317")]
    public void Check_ListsTheWrongRows_WithTheirReasons_AndRegisterStaysDisabled()
    {
        var page = RenderAs("admin");
        Pick(page, BadFile);

        Click(page, "check");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Checked.Should().Equal(BadFile);
        Grid(page).Column("row").Should().Equal("2", "2");
        Grid(page).Column("column").Should().Equal("rep", "cName");
        Grid(page).Column("value").Should().Equal("NOBODY", "ALPHA");
        Grid(page).Text(0, "reason").Should().Be("SALES_REP 코드 값 'NOBODY'이(가) 올바르지 않습니다.");
        Grid(page).Text(1, "reason").Should().Be("고객 이름 'ALPHA'은(는) 이미 있습니다.");
        page.Field($"{Screen}-search-row-count").Value.Should().Be("2");
        Notice(page).Should().Be("2행을 검사했고 1개 행에 오류가 있습니다. 파일을 고쳐 다시 올리세요.");
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        _api.Saved.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-048-T04"), Trait("Rule", "SD-BR-317")]
    public void Register_AfterACheckWithoutWrongRows_SavesTheSameFile_AndShowsTheCount()
    {
        var page = RenderAs("admin");
        Pick(page, GoodFile);
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();

        Click(page, "check");
        page.WaitForAssertion(() => Notice(page).Should().Be("2행을 검사했고 오류가 없습니다. 등록할 수 있습니다."));
        Grid(page).Rows.Should().BeEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeFalse();

        Click(page, "register");

        page.WaitForAssertion(() => Notice(page).Should().Be("고객 2건을 등록했습니다."));
        _confirm.Questions.Should().Equal("고객 2건을 등록할까요?");
        _api.Saved.Should().Equal(GoodFile);
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeTrue();
        page.Field($"{Screen}-search-row-count").Value.Should().BeNullOrEmpty();
    }

    [Fact, Trait("Rule", "SD-BR-317")]
    public void Register_NotConfirmed_SavesNothing()
    {
        _confirm.Answer = false;
        var page = RenderAs("admin");
        Pick(page, GoodFile);
        Click(page, "check");
        page.WaitForAssertion(() => Button(page, "register").HasAttribute("disabled").Should().BeFalse());

        Click(page, "register");

        _api.Saved.Should().BeEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "SD-UC-048-T01"), Trait("Rule", "SD-BR-315")]
    public void Check_AWrongFile_ShowsTheFileProblem_AndNoRow()
    {
        var page = RenderAs("admin");
        Pick(page, NoZipFile);

        Click(page, "check");

        page.WaitForAssertion(() => Error(page).Should().Be("고객 파일을 쓸 수 없습니다: 필수 열 zipCode이(가) 없습니다"));
        Grid(page).Rows.Should().BeEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UC-048-T05"), Trait("Rule", "SD-BR-318")]
    public void WithoutFullAccess_TheFileCheckAndRegisterAreDisabled_NotHidden()
    {
        var page = RenderAs("viewer");

        page.Find($"[data-testid={Screen}-search-file]").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeTrue();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "template").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Rule", "SD-BR-315")]
    public void Template_DownloadsTheEmptyFile()
    {
        var page = RenderAs("admin");

        Click(page, "template");

        page.WaitForAssertion(() => _api.Templates.Should().Be(1));
        page.FindAll($"[data-testid={Screen}-message-template]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsAndReasonsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");
        Pick(page, BadFile);

        Click(page, "check");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Row No.", "Column", "Value", "Reason");
        Grid(page).Text(0, "reason").Should().Be("'NOBODY' is not a valid SALES_REP code.");
        page.Markup.Should().Contain("Customer Upload").And.Contain("Customer File (CSV)").And.Contain("Rows Checked")
            .And.Contain("Download Template").And.Contain("Register");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");
        Pick(page, BadFile);
        Click(page, "check");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^customer-upload(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Pick(IRenderedComponent<CustomerUpload> page, string content)
    {
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(content, "customers.csv", contentType: "text/csv"));
        page.WaitForAssertion(() => Button(page, "check").HasAttribute("disabled").Should().BeFalse());
    }

    private static void Click(IRenderedComponent<CustomerUpload> page, string command) => Button(page, command).Click();

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<CustomerUpload> page, string command) =>
        page.Find($"[data-testid={Screen}-toolbar-{command}]");

    private static string Notice(IRenderedComponent<CustomerUpload> page) =>
        page.Find($"[data-testid={Screen}-message][data-level=info]").TextContent;

    private static string Error(IRenderedComponent<CustomerUpload> page) =>
        page.Find($"[data-testid={Screen}-message][data-level=error]").TextContent;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<CustomerUpload> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CustomerUpload>();
        page.WaitForAssertion(() => page.FindAll($"[data-testid={Screen}-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<CustomerUploadErrorRow> Grid(IRenderedComponent<CustomerUpload> page) =>
        page.DataGrid<CustomerUploadErrorRow, CustomerUpload>($"{Screen}-grid");

    /// <summary>
    /// The API as it answers these files: no zipCode column is a wrong file; a second ALPHA with rep NOBODY is one wrong row with two
    /// errors; a good file has two rows and saves them.
    /// </summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Checked { get; } = [];

        public List<string> Saved { get; } = [];

        public int Templates { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/" + CustomerRoutes.UploadTemplate)
            {
                Templates++;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("cName,phone1,rep,zipCode\n"u8.ToArray()) };
            }
            if (path != "/" + CustomerRoutes.UploadValidate && path != "/" + CustomerRoutes.Uploads)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            var form = (MultipartFormDataContent)request.Content!;
            var file = form.Single();
            file.Headers.ContentDisposition!.Name.Should().Be(CustomerRoutes.UploadFormField);
            var text = await file.ReadAsStringAsync(cancellationToken);
            if (!text.StartsWith("cName,phone1,rep,zipCode", StringComparison.Ordinal))
            {
                return Problem(HttpStatusCode.UnprocessableEntity, "SD-E-315", ["MISSING_COLUMN", "zipCode"]);
            }
            CustomerUploadErrorDto[] errors = text == BadFile
                ? [new(2, "rep", "NOBODY", "Common-E-002", ["SALES_REP", "NOBODY"]), new(2, "cName", "ALPHA", "SD-E-302", ["ALPHA"])]
                : [];
            if (path == "/" + CustomerRoutes.UploadValidate)
            {
                Checked.Add(text);
                return Json(new CustomerUploadCheckDto(2, errors));
            }
            if (errors.Length > 0)
            {
                return Problem(HttpStatusCode.BadRequest, "SD-E-317", ["1"]);
            }
            Saved.Add(text);
            return Json(new CustomerUploadResultDto(2));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

        private static HttpResponseMessage Problem(HttpStatusCode status, string code, string[] args) => new(status)
        {
            Content = JsonContent.Create(new { status = (int)status, code, args }, mediaType: new("application/problem+json")),
        };
    }
}
