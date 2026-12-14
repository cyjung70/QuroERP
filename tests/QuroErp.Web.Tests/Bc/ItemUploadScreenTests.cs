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
using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Pages.Bc.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Item upload screen /bc/item-upload (BC-UC-025, TASK-BC-050) against a fake API.</summary>
public class ItemUploadScreenTests : BunitContext
{
    private const string Screen = "item-upload";
    private const string GoodFile = "ItemCd,ItemName,ItemType,Unit,ItemClass\nA100,APPLE,INVENTORY,EA,FRUIT\nB100,BANANA,INVENTORY,EA,FRUIT\n";
    private const string BadFile = "ItemCd,ItemName,ItemType,Unit,ItemClass\nA100,APPLE,INVENTORY,EA,FRUIT\nA100,APPLE,INVENTORY,EA,NOPE\n";
    private const string ChangedFile = "ItemCd,ItemName,ItemType,Unit,ItemClass\nC100,CHERRY,INVENTORY,EA,FRUIT\n";
    private const string NoClassFile = "ItemCd,ItemName,ItemType,Unit\nA100,APPLE,INVENTORY,EA\n";

    private readonly FakeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public ItemUploadScreenTests()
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
        Services.AddHttpClient<ItemUploadApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "BC-UC-025-T02"), Trait("Id", "BC-UC-025-T03"), Trait("Rule", "MM-BR-827"), Trait("Rule", "MM-BR-828")]
    public void Check_ListsTheWrongRows_WithTheirReasons_AndRegisterStaysDisabled()
    {
        _api.Errors = [new(2, "ItemClass", "NOPE", "Common-E-002"), new(4, "ItemCd", "A100", "MM-E-801")];
        var page = RenderAs("admin");
        Pick(page, BadFile);

        Click(page, "check");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(2));
        _api.Checked.Should().Equal(BadFile);
        Grid(page).Column("row").Should().Equal("2", "4");
        Grid(page).Column("column").Should().Equal("ItemClass", "ItemCd");
        Grid(page).Column("value").Should().Equal("NOPE", "A100");
        Grid(page).Text(0, "reason").Should().Be("품목군 코드 값 'NOPE'이(가) 올바르지 않습니다.");
        Grid(page).Text(1, "reason").Should().StartWith("품목 코드 'A100'을(를) 쓸 수 없습니다.");
        page.Field($"{Screen}-search-row-count").Value.Should().Be("2");
        Notice(page).Should().Be("2행을 검사했고 2개 행에 오류가 있습니다. 파일을 고쳐 다시 올리세요.");
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        _api.Saved.Should().BeEmpty();
    }

    [Theory, Trait("Rule", "MM-BR-826"), Trait("Rule", "MM-BR-827"), Trait("Rule", "MM-BR-825")]
    [InlineData(null, "A100,APPLE", "MM-E-826", "The number of values does not match the heading.")]
    [InlineData("UsdPrc", "abc", "MM-E-826", "The Purchase Price value 'abc' cannot be read. Enter a number, or true or false.")]
    [InlineData("ItemName", "", "MM-E-802", "Enter the required field Item Name.")]
    [InlineData("UsdPrc", "-1", "MM-E-803", "Purchase Price must be 0 or more.")]
    [InlineData("ItemDesc", "LONG", "MM-E-825", "The ItemDesc value is too long.")]
    [InlineData("UpcCode", "880", "MM-E-817", "Barcode '880' is already used by another item or an earlier row of the file.")]
    [InlineData("VatKind", "X", "MM-E-831", "VAT kind 'X' is not valid. Choose TAXABLE or EXEMPT.")]
    [InlineData("LotManaged", "true", "MM-E-351", "Lot management can be turned on only for an item with its own stock (Inventory or Set).")]
    [InlineData("LocationManaged", "true", "MM-E-834", "Location management can be turned on only for an item with its own stock (Inventory or Set).")]
    [InlineData("ItemCd", null, "MM-E-999", "The request could not be processed. Please try again later.")]
    public void Reason_IsAMessageWithTheColumnAndValue(string? column, string? value, string code, string expected)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        _api.Errors = [new(1, column, value, code)];
        var page = RenderAs("admin");
        Pick(page, BadFile);

        Click(page, "check");

        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(1));
        Grid(page).Text(0, "reason").Should().Be(expected);
    }

    [Fact, Trait("Id", "BC-UC-025-T04"), Trait("Rule", "MM-BR-828")]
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

        page.WaitForAssertion(() => Notice(page).Should().Be("품목 2건을 등록했습니다."));
        _confirm.Questions.Should().Equal("품목 2건을 등록할까요?");
        _api.Saved.Should().Equal(GoodFile);
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeTrue();
        page.Field($"{Screen}-search-row-count").Value.Should().BeNullOrEmpty();
    }

    [Fact, Trait("Rule", "MM-BR-828")]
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

    [Fact, Trait("Id", "BC-UC-025-T02"), Trait("Rule", "MM-BR-828")]
    public void Register_RowsWentWrongSinceTheCheck_ShowsTheError_AndNeedsANewCheck()
    {
        var page = RenderAs("admin");
        Pick(page, GoodFile);
        Click(page, "check");
        page.WaitForAssertion(() => Button(page, "register").HasAttribute("disabled").Should().BeFalse());
        _api.Errors = [new(1, "ItemCd", "A100", "MM-E-801")];

        Click(page, "register");

        page.WaitForAssertion(() => Error(page).Should().Be("오류 행이 1개 있어 아무 품목도 등록하지 않았습니다. 파일을 고쳐 다시 올리세요."));
        _api.Saved.Should().BeEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Rule", "MM-BR-828")]
    public void PickingAnotherFile_ClearsTheLastCheck()
    {
        _api.Errors = [new(1, "ItemCd", "A100", "MM-E-801")];
        var page = RenderAs("admin");
        Pick(page, BadFile);
        Click(page, "check");
        page.WaitForAssertion(() => Grid(page).Rows.Should().HaveCount(1));

        Pick(page, ChangedFile);

        page.WaitForAssertion(() => Grid(page).Rows.Should().BeEmpty());
        page.Field($"{Screen}-search-row-count").Value.Should().BeNullOrEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UC-025-T01"), Trait("Rule", "MM-BR-826")]
    public void Check_AWrongFile_ShowsTheFileError_AndNoRow()
    {
        var page = RenderAs("admin");
        Pick(page, NoClassFile);

        Click(page, "check");

        page.WaitForAssertion(() => Error(page).Should().StartWith("파일을 읽을 수 없습니다 (ItemClass)."));
        Grid(page).Rows.Should().BeEmpty();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UC-025-T01"), Trait("Rule", "MM-BR-826")]
    public void Check_AFileOver2MB_IsRefusedBeforeItIsSent()
    {
        var page = RenderAs("admin");
        Pick(page, new string('A', ItemUploadRoutes.MaxBytes + 1));

        Click(page, "check");

        page.WaitForAssertion(() => Error(page).Should().StartWith("파일을 읽을 수 없습니다 (2 MB보다 큰 파일)."));
        _api.Checked.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-025-T05"), Trait("Rule", "MM-BR-829")]
    public void WithoutFullAccess_TheFileCheckAndRegisterAreDisabled_NotHidden()
    {
        var page = RenderAs("viewer");

        page.Find($"[data-testid={Screen}-search-file]").HasAttribute("disabled").Should().BeTrue();
        Button(page, "check").HasAttribute("disabled").Should().BeTrue();
        Button(page, "register").HasAttribute("disabled").Should().BeTrue();
        Button(page, "template").HasAttribute("disabled").Should().BeFalse();
    }

    [Theory, Trait("Id", "BC-UC-025-T05"), Trait("Rule", "MM-BR-829")]
    [InlineData(true)]
    [InlineData(false)]
    public void WriteAccess_IsThatOfTheItemMasterScreen(bool canWrite)
    {
        var access = new FakeScreenAccess(canWrite);
        Services.AddSingleton<IScreenAccess>(access);

        var page = RenderAs("user");

        access.Asked.Should().Contain("/bc/item").And.NotContain("/bc/item-upload");
        page.Find($"[data-testid={Screen}-search-file]").HasAttribute("disabled").Should().Be(!canWrite);
    }

    [Fact, Trait("Id", "BC-UC-025-T05"), Trait("Rule", "MM-BR-829")]
    public void Check_TheApiRefusesWith403_ShowsThePermissionMessage()
    {
        _api.Forbidden = true;
        var page = RenderAs("admin");
        Pick(page, GoodFile);

        Click(page, "check");

        page.WaitForAssertion(() => Error(page).Should().Be("이 작업을 할 권한이 없습니다. 관리자에게 권한을 요청하세요."));
    }

    [Fact, Trait("Rule", "MM-BR-826")]
    public void Template_DownloadsTheEmptyFile()
    {
        var page = RenderAs("admin");

        Click(page, "template");

        page.WaitForAssertion(() => _api.Templates.Should().Be(1));
        page.FindAll($"[data-testid={Screen}-message-template]").Should().BeEmpty();
    }

    [Fact]
    public void English_ShowsTheLabelsInEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        var page = RenderAs("admin");

        Grid(page).Headers.Select(h => h.Title).Should().ContainInOrder("Row No.", "Column", "Value", "Reason");
        page.Markup.Should().Contain("Item Upload").And.Contain("Item File (CSV)").And.Contain("Rows Checked")
            .And.Contain("Download Template").And.Contain("Register");
    }

    [Fact]
    public void EveryInputButtonAndGrid_HasTestIdByRule()
    {
        var page = RenderAs("admin");

        var elements = page.FindAll("input, select, textarea, button:not([hidden]), .quro-grid");
        elements.Should().NotBeEmpty();
        elements.Select(DataGridPageExtensions.TestIdOf).Should()
            .OnlyContain(id => id != null
                && System.Text.RegularExpressions.Regex.IsMatch(id, "^item-upload(-(search|grid|toolbar|message)(-[a-z0-9]+)*)?$"));
    }

    private static void Pick(IRenderedComponent<ItemUpload> page, string content)
    {
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(content, "items.csv", contentType: "text/csv"));
        page.WaitForAssertion(() => Button(page, "check").HasAttribute("disabled").Should().BeFalse());
    }

    private static void Click(IRenderedComponent<ItemUpload> page, string command) => Button(page, command).Click();

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<ItemUpload> page, string command) =>
        page.Find($"[data-testid={Screen}-toolbar-{command}]");

    private static string Notice(IRenderedComponent<ItemUpload> page) =>
        page.Find($"[data-testid={Screen}-message][data-level=info]").TextContent;

    private static string Error(IRenderedComponent<ItemUpload> page) =>
        page.Find($"[data-testid={Screen}-message][data-level=error]").TextContent;

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private IRenderedComponent<ItemUpload> RenderAs(string role)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ItemUpload>();
        page.WaitForAssertion(() => page.FindAll($"[data-testid={Screen}-toolbar-search]").Should().NotBeEmpty());
        return page;
    }

    private static DataGridPage<ItemUploadErrorRow> Grid(IRenderedComponent<ItemUpload> page) =>
        page.DataGrid<ItemUploadErrorRow, ItemUpload>($"{Screen}-grid");

    /// <summary>The API: a file without the ItemClass column is wrong; any other file has two rows and the given wrong rows.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Checked { get; } = [];

        public List<string> Saved { get; } = [];

        public ItemUploadErrorDto[] Errors { get; set; } = [];

        public bool Forbidden { get; set; }

        public int Templates { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/bc/items/uploads/template.csv")
            {
                Templates++;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("ItemCd,ItemName\r\n"u8.ToArray()) };
            }
            if (Forbidden)
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }
            var form = (MultipartFormDataContent)request.Content!;
            var file = form.Single();
            file.Headers.ContentDisposition!.Name.Should().Be(ItemUploadRoutes.FormField);
            var text = await file.ReadAsStringAsync(cancellationToken);
            if (!text.Contains("ItemClass", StringComparison.Ordinal))
            {
                return Problem("MM-E-826", ["ItemClass"]);
            }
            if (path == "/api/bc/items/uploads/validate")
            {
                Checked.Add(text);
                return Json(new ItemUploadCheckDto(2, Errors, Errors.Length > 0 ? "MM-E-828" : null));
            }
            path.Should().Be("/api/bc/items/uploads");
            if (Errors.Length > 0)
            {
                return Problem("MM-E-828", [Errors.Length.ToString(CultureInfo.InvariantCulture)]);
            }
            Saved.Add(text);
            return Json(new ItemUploadResultDto(2));
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

        private static HttpResponseMessage Problem(string code, string[] args) => new(HttpStatusCode.BadRequest)
        {
            Content = JsonContent.Create(new { status = 400, code, args }, mediaType: new("application/problem+json")),
        };
    }
}
