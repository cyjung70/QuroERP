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
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Mm;
using QuroErp.Web.Components.Pages.Mm.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Mm.Vendors;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Mm;

/// <summary>Vendor upload screen /mm/vendor-upload (MM-UC-028, TASK-MM-041) against a fake API.</summary>
public class VendorUploadScreenTests : BunitContext
{
    private const string Screen = "vendor-upload";
    private const string Header = "VName,Phone1,ZipCode,Terms";
    private const string GoodFile = Header + "\nALPHA SUPPLY,214-555-0100,75001,NET 30\nBETA PARTS,214-555-0101,75002,NET 30\n";
    private const string BadFile = Header + "\nALPHA SUPPLY,214-555-0100,75001,NET 30\nALPHA SUPPLY,214-555-0101,75002,NET 99\n";
    private const string NoZipFile = "VName,Phone1\nALPHA SUPPLY,214-555-0100\n";

    private readonly FakeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public VendorUploadScreenTests()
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
        Services.AddHttpClient<VendorUploadApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "MM-UC-028-T02"), Trait("Id", "MM-UC-028-T03"), Trait("Rule", "MM-BR-861"), Trait("Rule", "MM-BR-862")]
    public void Check_ListsTheWrongRows_WithTheirReasons_AndRegisterStaysDisabled()
    {
        var page = RenderAs("admin");
        Pick(page, BadFile);

        Click(page, "check");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Checked.Should().Equal(BadFile);
        Grid(page).Column("row").Should().Equal("2", "2");
        Grid(page).Column("column").Should().Equal("Terms", "VName");
        Grid(page).Column("value").Should().Equal("NET 99", "ALPHA SUPPLY");
        Grid(page).Text(0, "reason").Should().Be("TERMS 코드 값 'NET 99'이(가) 올바르지 않습니다.");
        Grid(page).Text(1, "reason").Should().Be("공급자 이름 'ALPHA SUPPLY'은(는) 이미 있습니다.");
        page.Field($"{Screen}-search-row-count").Value.Should().Be("2");
        Notice(page).Should().Be("2행을 검사했고 1개 행에 오류가 있습니다. 파일을 고쳐 다시 올리세요.");
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        _api.Saved.Should().BeEmpty();
    }

    [Fact, Trait("Id", "MM-UC-028-T04"), Trait("Rule", "MM-BR-862")]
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

        page.WaitForAssertion(() => Notice(page).Should().Be("공급자 2건을 등록했습니다."));
        _confirm.Questions.Should().Equal("공급자 2건을 등록할까요?");
        _api.Saved.Should().Equal(GoodFile);
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeTrue();
        page.Field($"{Screen}-search-row-count").Value.Should().BeNullOrEmpty();
    }

    [Fact, Trait("Rule", "MM-BR-862")]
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

    [Fact, Trait("Id", "MM-UC-028-T01"), Trait("Rule", "MM-BR-860")]
    public void Check_AWrongFile_ShowsTheFileProblem_AndNoRow()
    {
        var page = RenderAs("admin");
        Pick(page, NoZipFile);

        Click(page, "check");

        page.WaitForAssertion(() => Error(page).Should().Be("공급자 파일을 쓸 수 없습니다: 필수 열 ZipCode이(가) 없습니다"));
        Grid(page).Rows.Should().BeEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "MM-UC-028-T05"), Trait("Rule", "MM-BR-863")]
    public void WithoutFullAccess_TheFileCheckAndRegisterAreDisabled_NotHidden()
    {
        var page = RenderAs("viewer");

        page.Find($"[data-testid={Screen}-search-file]").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeTrue();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "template").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Rule", "MM-BR-860")]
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
        Grid(page).Text(0, "reason").Should().Be("'NET 99' is not a valid TERMS code.");
        page.Markup.Should().Contain("Vendor Upload").And.Contain("Vendor File (CSV)").And.Contain("Rows Checked")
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
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^vendor-upload(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Pick(IRenderedComponent<VendorUpload> page, string content)
    {
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(content, "vendors.csv", contentType: "text/csv"));
        page.WaitForAssertion(() => Button(page, "check").HasAttribute("disabled").Should().BeFalse());
    }

    private static void Click(IRenderedComponent<VendorUpload> page, string command) => Button(page, command).Click();

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<VendorUpload> page, string command) =>
        page.Find($"[data-testid={Screen}-toolbar-{command}]");

    private static string Notice(IRenderedComponent<VendorUpload> page) =>
        page.Find($"[data-testid={Screen}-message][data-level=info]").TextContent;

    private static string Error(IRenderedComponent<VendorUpload> page) =>
        page.Find($"[data-testid={Screen}-message][data-level=error]").TextContent;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<VendorUpload> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<VendorUpload>();
        page.WaitForAssertion(() => page.FindAll($"[data-testid={Screen}-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<VendorUploadErrorRow> Grid(IRenderedComponent<VendorUpload> page) =>
        page.DataGrid<VendorUploadErrorRow, VendorUpload>($"{Screen}-grid");

    /// <summary>
    /// The API as it answers these files: no ZipCode column is a wrong file; a second ALPHA SUPPLY with terms NET 99 is one wrong row
    /// with two errors; a good file has two rows and saves them.
    /// </summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        private const string Save = "/" + VendorUploadRoutes.Base;
        private const string Validate = Save + "/" + VendorUploadRoutes.Validate;

        public List<string> Checked { get; } = [];

        public List<string> Saved { get; } = [];

        public int Templates { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == Save + "/" + VendorUploadRoutes.Template)
            {
                Templates++;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("VName,Phone1,ZipCode\n"u8.ToArray()) };
            }
            if (path != Validate && path != Save)
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            var form = (MultipartFormDataContent)request.Content!;
            var file = form.Single();
            file.Headers.ContentDisposition!.Name.Should().Be(VendorUploadRoutes.FileFormField);
            var text = await file.ReadAsStringAsync(cancellationToken);
            if (!text.StartsWith(Header, StringComparison.Ordinal))
            {
                return Problem(HttpStatusCode.BadRequest, "MM-E-860", ["MissingColumn", "ZipCode"]);
            }
            VendorUploadErrorDto[] errors = text == BadFile
                ? [new(2, "Terms", "NET 99", "Common-E-002", ["TERMS", "NET 99"]), new(2, "VName", "ALPHA SUPPLY", "MM-E-852", ["ALPHA SUPPLY"])]
                : [];
            if (path == Validate)
            {
                Checked.Add(text);
                return Json(new VendorUploadCheckDto(2, errors, errors.Length > 0 ? "MM-E-862" : null));
            }
            if (errors.Length > 0)
            {
                return Problem(HttpStatusCode.BadRequest, "MM-E-862", ["1"]);
            }
            Saved.Add(text);
            return Json(new VendorUploadResultDto(2));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

        private static HttpResponseMessage Problem(HttpStatusCode status, string code, string[] args) => new(status)
        {
            Content = JsonContent.Create(new { status = (int)status, code, args }, mediaType: new("application/problem+json")),
        };
    }
}
