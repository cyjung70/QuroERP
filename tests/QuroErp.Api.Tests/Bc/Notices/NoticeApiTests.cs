using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Api.Tests.Bc.Notices;

/// <summary>
/// /api/bc/notices and /api/bc/notice-comments (notice-board.md 3, BC-BR-651~656). The signed-in admin kim (7) has Full Access on
/// the company menu, so may pin any notice. Notices of user 99 stand for another author. Each test uses its own factory.
/// </summary>
public class NoticeApiTests
{
    private const long Kim = 7;
    private const long OtherAuthor = 99;

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651"), Trait("Rule", "BC-BR-654")]
    public async Task CreateListAndGet_ByTheSignedInUser_Returns201WithLocation_NotPinned_AndCanEdit()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        factory.Notices.Add(OtherAuthor, ApiFactory.CompanyId, title: "Older");
        factory.Notices.Add(OtherAuthor, ApiFactory.CompanyId + 100, title: "Elsewhere");

        using var created = await client.PostAsJsonAsync(NoticeRoutes.Base, new CreateNoticeRequest(" Holiday ", "Closed on Friday"));
        var notice = (await created.Content.ReadFromJsonAsync<NoticeDto>())!;
        var list = await client.GetFromJsonAsync<NoticeListDto>(NoticeRoutes.List(1, 10));
        var read = await client.GetFromJsonAsync<NoticeDto>(created.Headers.Location);

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        created.Headers.Location!.AbsolutePath.Should().Be("/" + NoticeRoutes.For(notice.Id));
        notice.Should().BeEquivalentTo(new { Title = "Holiday", Body = "Closed on Friday", AuthorUserId = Kim, Pinned = false, CanEdit = true, Version = 1 });
        list!.Total.Should().Be(2);
        list.Items.Select(i => i.Title).Should().Equal("Holiday", "Older");
        read!.Id.Should().Be(notice.Id);
        read.CanEdit.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    public async Task Pin_ByAFullAccessAdminWhoIsNotTheAuthor_Returns200_AndTheNoticeListsFirst()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(OtherAuthor, ApiFactory.CompanyId, title: "Theirs");
        factory.Notices.Add(OtherAuthor, ApiFactory.CompanyId, title: "Newer");

        using var pinned = await client.PutAsJsonAsync(NoticeRoutes.PinOf(id), new PinNoticeRequest(true, 1));
        var list = await client.GetFromJsonAsync<NoticeListDto>(NoticeRoutes.List(1, 10));

        pinned.StatusCode.Should().Be(HttpStatusCode.OK);
        (await pinned.Content.ReadFromJsonAsync<NoticeDto>()).Should().BeEquivalentTo(new { Pinned = true, Version = 2, CanEdit = false });
        list!.Items.Select(i => (i.Title, i.Pinned)).Should().Equal(("Theirs", true), ("Newer", false));
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    public async Task Pin_ByTheAuthorWithoutFullAccess_Returns403CommonE007_AndKeepsTheFlag()
    {
        await using var factory = new ApiFactory();
        var client = await UserAsync(factory);
        var id = factory.Notices.Add(ApiFactory.ProfileUserKey, ApiFactory.CompanyId);

        using var response = await client.PutAsJsonAsync(NoticeRoutes.PinOf(id), new PinNoticeRequest(true, 1));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-007");
        factory.Notices.Notices.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Pinned = false, Version = 1 });
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    public async Task Update_WithAPinnedField_Returns400_AndWithoutIt_KeepsThePinnedFlag()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(Kim, ApiFactory.CompanyId, pinned: true);

        using var withPinned = await client.PutAsJsonAsync(NoticeRoutes.For(id), new { title = "New", body = "B", pinned = false, version = 1 });
        using var update = await client.PutAsJsonAsync(NoticeRoutes.For(id), new UpdateNoticeRequest("New", "B", 1));

        withPinned.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        update.StatusCode.Should().Be(HttpStatusCode.OK);
        (await update.Content.ReadFromJsonAsync<NoticeDto>()).Should().BeEquivalentTo(new { Title = "New", Pinned = true, Version = 2 });
    }

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651")]
    public async Task Get_NoticeOfAnotherCompany_Returns404CommonE006()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(OtherAuthor, ApiFactory.CompanyId + 100);

        using var response = await client.GetAsync(NoticeRoutes.For(id));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-006");
    }

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651")]
    public async Task List_WithoutSignIn_Returns401()
    {
        await using var factory = new ApiFactory();

        using var response = await factory.CreateClient().GetAsync(NoticeRoutes.Base);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    public async Task Create_WithoutTitle_AndTooLong_Returns400WithEveryFieldError()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();

        using var missing = await client.PostAsJsonAsync(NoticeRoutes.Base, new CreateNoticeRequest(" ", null));
        using var tooLong = await client.PostAsJsonAsync(NoticeRoutes.Base, new CreateNoticeRequest(new string('a', 201), "b"));

        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await missing.ReadProblemAsync();
        problem.GetProperty("code").GetString().Should().Be("Validation.Required");
        problem.GetProperty("errors").EnumerateArray()
            .Select(e => (e.GetProperty("row").GetInt32(), e.GetProperty("column").GetString(), e.GetProperty("reason").GetString()))
            .Should().Equal((0, "title", "Validation.Required"), (0, "body", "Validation.Required"));
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var lengthError = (await tooLong.ReadProblemAsync()).GetProperty("errors")[0];
        lengthError.GetProperty("reason").GetString().Should().Be("Validation.MaxLength");
        lengthError.GetProperty("args")[0].GetInt32().Should().Be(200);
        factory.Notices.Notices.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-653"), Trait("Rule", "BC-BR-653")]
    public async Task UpdateAndDelete_AnotherUsersNotice_Return403BcE651()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(OtherAuthor, ApiFactory.CompanyId);

        using var update = await client.PutAsJsonAsync(NoticeRoutes.For(id), new UpdateNoticeRequest("New", "New", 1));
        using var delete = await client.DeleteAsync(NoticeRoutes.Delete(id, 1));

        update.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await update.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("BC-E-651");
        delete.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await delete.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("BC-E-651");
        factory.Notices.Notices.Should().ContainSingle().Which.Title.Should().Be("Title");
    }

    [Fact, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-655"), Trait("Rule", "BC-BR-653")]
    public async Task Comments_WriteChangeDelete_AndDeletingTheNoticeTakesThemAlong()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(Kim, ApiFactory.CompanyId);

        using var added = await client.PostAsJsonAsync(NoticeRoutes.CommentsOf(id), new CreateNoticeCommentRequest("first"));
        var comment = (await added.Content.ReadFromJsonAsync<NoticeCommentDto>())!;
        using var changed = await client.PutAsJsonAsync(NoticeRoutes.Comment(comment.Id), new UpdateNoticeCommentRequest("second", 1));
        using var tooLong = await client.PostAsJsonAsync(NoticeRoutes.CommentsOf(id), new CreateNoticeCommentRequest(new string('x', 1001)));
        var read = await client.GetFromJsonAsync<NoticeDto>(NoticeRoutes.For(id));
        using var deleted = await client.DeleteAsync(NoticeRoutes.Delete(id, 1));

        added.StatusCode.Should().Be(HttpStatusCode.Created);
        added.Headers.Location!.AbsolutePath.Should().Be("/" + NoticeRoutes.For(id));
        comment.Should().BeEquivalentTo(new { NoticeId = id, Body = "first", AuthorUserId = Kim, CanEdit = true, Version = 1 });
        changed.StatusCode.Should().Be(HttpStatusCode.OK);
        tooLong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        read!.Comments.Should().ContainSingle().Which.Body.Should().Be("second");
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        factory.Notices.Notices.Should().BeEmpty();
        factory.Notices.Comments.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-655")]
    public async Task ChangeOrDelete_AnotherUsersComment_Returns403BcE651()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(Kim, ApiFactory.CompanyId);
        var commentId = await factory.Notices.InsertCommentAsync(id, "theirs", OtherAuthor, "lee", ApiFactory.CompanyId, null!, CancellationToken.None);

        using var update = await client.PutAsJsonAsync(NoticeRoutes.Comment(commentId), new UpdateNoticeCommentRequest("mine", 1));
        using var delete = await client.DeleteAsync(NoticeRoutes.DeleteComment(commentId, 1));

        (await update.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("BC-E-651");
        (await delete.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("BC-E-651");
        update.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        delete.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact, Trait("Id", "BC-UT-656"), Trait("Rule", "BC-BR-656")]
    public async Task Update_WithAnOldVersion_Returns409CommonE004()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AdminAsync();
        var id = factory.Notices.Add(Kim, ApiFactory.CompanyId);

        using var first = await client.PutAsJsonAsync(NoticeRoutes.For(id), new UpdateNoticeRequest("One", "B", 1));
        using var second = await client.PutAsJsonAsync(NoticeRoutes.For(id), new UpdateNoticeRequest("Two", "B", 1));

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        (await first.Content.ReadFromJsonAsync<NoticeDto>())!.Version.Should().Be(2);
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await second.ReadProblemAsync()).GetProperty("code").GetString().Should().Be("Common-E-004");
    }

    // profile (16): a plain user without the company menu
    private static async Task<HttpClient> UserAsync(ApiFactory factory)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            AuthRoutes.Login, new LoginRequest(ApiFactory.CompanyCode, ApiFactory.ProfileUserId, ApiFactory.Password));
        response.EnsureSuccessStatusCode();
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
