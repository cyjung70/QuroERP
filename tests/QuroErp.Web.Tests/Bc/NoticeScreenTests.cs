using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Notices;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Bc;

/// <summary>
/// Notice board screens (TASK-CORE-120, notice-board.md 4) against a fake notice API: change and delete only for the author
/// (canEdit), the body and comments drawn as text, comments added, and the read-only list opening a notice.
/// </summary>
public class NoticeScreenTests : BunitContext
{
    private const string MarkupBody = "<b>Bold</b> <script>alert('x')</script>\nSecond line";
    private readonly FakeNoticeApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public NoticeScreenTests()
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
        Services.AddHttpClient<NoticeApiClient>(http => http.BaseAddress = new Uri("http://api.test"))
            .ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
    }

    [Fact, Trait("Id", "CORE-120-UT-05"), Trait("Rule", "BC-BR-653")]
    public void TheAuthor_CanChangeAndDelete_AndTheSaveSendsTheVersionRead()
    {
        _api.Notice = Notice(canEdit: true);

        var page = RenderNotice(7);

        page.WaitForAssertion(() => page.Find("input[data-testid=notice-header-title]")
            .HasAttribute("readonly").Should().BeFalse());
        page.Find("[data-testid=notice-toolbar-save]").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=notice-toolbar-delete]").HasAttribute("disabled").Should().BeFalse();

        page.Find("textarea[data-testid=notice-header-body]").Change("New body");
        page.Find("[data-testid=notice-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Updates.Should().ContainSingle());
        _api.Updates[0].Should().Be(new UpdateNoticeRequest("Holiday schedule", "New body", 3));
    }

    [Fact, Trait("Id", "CORE-120-UT-06"), Trait("Rule", "BC-BR-653")]
    public void AnotherUser_SeesTheNoticeReadOnly_WithChangeAndDeleteOff_ButCanComment()
    {
        _api.Notice = Notice(canEdit: false);

        var page = RenderNotice(7);

        page.WaitForAssertion(() => page.Find("[data-testid=notice-toolbar-save]").HasAttribute("disabled").Should().BeTrue());
        page.Find("[data-testid=notice-toolbar-delete]").HasAttribute("disabled").Should().BeTrue();
        page.Find("textarea[data-testid=notice-header-body]").HasAttribute("readonly").Should().BeTrue();
        page.Find("[data-testid=notice-author]").TextContent.Should().Contain("작성자만 수정하거나 삭제할 수 있습니다.");

        page.Find("textarea[data-testid=notice-comment-input]").Change("Thanks");
        page.Find("[data-testid=notice-comment-add]").Click();

        page.WaitForAssertion(() => _api.Comments.Should().Equal("Thanks"));
        page.WaitForAssertion(() => page.FindAll("[data-testid=notice-comment-body]").Select(c => c.TextContent)
            .Should().Equal(MarkupBody, "Thanks"));
    }

    [Fact, Trait("Id", "CORE-120-UT-07"), Trait("Rule", "BC-BR-652")]
    public void TheBodyAndComments_WithMarkup_AreShownAsText()
    {
        _api.Notice = Notice(canEdit: false);

        var page = RenderNotice(7);

        page.WaitForAssertion(() => page.Find("textarea[data-testid=notice-header-body]").GetAttribute("value").Should().Be(MarkupBody));
        page.Find("[data-testid=notice-comment-body]").TextContent.Should().Be(MarkupBody);
        page.Find("[data-testid=notice]").QuerySelectorAll("b, script").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-120-UT-08"), Trait("Rule", "BC-BR-651")]
    public void ANewNotice_IsWrittenByAnyone_AndStaysOnTheScreenOnceSaved()
    {
        var page = RenderNotice(null);

        page.Find("[data-testid=notice-toolbar-delete]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll("[data-testid=notice-comments]").Should().BeEmpty();
        page.Find("input[data-testid=notice-header-title]").Change("Parking");
        page.Find("textarea[data-testid=notice-header-body]").Change("Use level B2.");
        page.Find("[data-testid=notice-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Created.Should().Equal(new CreateNoticeRequest("Parking", "Use level B2.")));
        page.WaitForAssertion(() => page.Find("[data-testid=notice-comments]").Should().NotBeNull());
        page.Find("[data-testid=notice-toolbar-delete]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-120-UT-09"), Trait("Rule", "BC-BR-654")]
    public void TheList_IsReadOnly_AndOpensTheNoticeOrANewOne()
    {
        _api.Notice = Notice(canEdit: false);
        SignIn();

        var page = Render<NoticeList>();

        var grid = page.DataGrid<NoticeListItemDto, NoticeList>("notice-list-grid");
        page.WaitForAssertion(() => grid.Rows.Should().HaveCount(1));
        page.FindAll("[data-testid=notice-list-toolbar-save]").Should().BeEmpty();
        grid.Click(0, QuroListGrid<NoticeListItemDto>.SelectField);
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.Should().EndWith("/bc/notice/7");

        page.Find("[data-testid=notice-list-toolbar-new]").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.Should().EndWith("/bc/notice/new");
    }

    private IRenderedComponent<NoticeEntry> RenderNotice(long? id)
    {
        SignIn();
        var page = Render<NoticeEntry>(p => p.Add(x => x.Id, id));
        if (id is not null)
        {
            page.WaitForAssertion(() => _api.Reads.Should().BeGreaterThan(0));
        }
        return page;
    }

    private void SignIn()
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse("token-user", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", "user", false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles("user");
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
    }

    private static NoticeDto Notice(bool canEdit)
    {
        var at = new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero);
        return new NoticeDto(7, "Holiday schedule", MarkupBody, 2, "Lee", false, canEdit, 3,
            [new NoticeCommentDto(70, 7, MarkupBody, 3, "Park", false, 1, at, "park", at, "park")], at, "lee", at, "lee");
    }

    /// <summary>Notice API over one notice: list, read, create, change and comments.</summary>
    private sealed class FakeNoticeApi : HttpMessageHandler
    {
        public NoticeDto? Notice { get; set; }

        public int Reads { get; private set; }

        public List<UpdateNoticeRequest> Updates { get; } = [];

        public List<CreateNoticeRequest> Created { get; } = [];

        public List<string?> Comments { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.TrimStart('/');
            if (request.Method == HttpMethod.Get && path == NoticeRoutes.Base)
            {
                NoticeListItemDto[] items = Notice is { } n ? [new(n.Id, n.Title, n.AuthorName, n.CreatedAt, n.Comments.Count, n.Pinned)] : [];
                return Json(new NoticeListDto(items, items.Length));
            }
            if (request.Method == HttpMethod.Post && path == NoticeRoutes.Base)
            {
                var create = (await request.Content!.ReadFromJsonAsync<CreateNoticeRequest>(cancellationToken))!;
                Created.Add(create);
                var at = DateTimeOffset.UtcNow;
                Notice = new NoticeDto(8, create.Title!, create.Body!, 1, "Kim", false, true, 1, [], at, "kim", at, "kim");
                return Json(Notice, HttpStatusCode.Created);
            }
            if (request.Method == HttpMethod.Post && path == NoticeRoutes.CommentsOf(Notice!.Id))
            {
                var comment = (await request.Content!.ReadFromJsonAsync<CreateNoticeCommentRequest>(cancellationToken))!;
                Comments.Add(comment.Body);
                var at = DateTimeOffset.UtcNow;
                var added = new NoticeCommentDto(71, Notice.Id, comment.Body!, 1, "Kim", true, 1, at, "kim", at, "kim");
                Notice = Notice with { Comments = [.. Notice.Comments, added] };
                return Json(added, HttpStatusCode.Created);
            }
            if (Notice is not null && path == NoticeRoutes.For(Notice.Id))
            {
                if (request.Method == HttpMethod.Get)
                {
                    Reads++;
                    return Json(Notice);
                }
                if (request.Method == HttpMethod.Put)
                {
                    var update = (await request.Content!.ReadFromJsonAsync<UpdateNoticeRequest>(cancellationToken))!;
                    Updates.Add(update);
                    Notice = Notice with { Title = update.Title!, Body = update.Body!, Version = Notice.Version + 1 };
                    return Json(Notice);
                }
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T body, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(body) };
    }
}
