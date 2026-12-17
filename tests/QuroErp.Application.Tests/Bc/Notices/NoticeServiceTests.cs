using System.Data;
using FluentAssertions;
using QuroErp.Application.Bc.Notices;
using QuroErp.Application.Common;
using QuroErp.Application.Tests.Common;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Domain.Bc.Notices;

namespace QuroErp.Application.Tests.Bc.Notices;

/// <summary>The notice board (notice-board.md, BC-BR-651~656) with fake storage. Users 7 (me) and 8 (other), company 1.</summary>
public class NoticeServiceTests
{
    private const long Me = 7;
    private const long Other = 8;
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly FakeNoticeRepository _repository = new();
    private readonly FakeUnitOfWorkFactory _uow = new();
    private readonly NoticeService _service;

    public NoticeServiceTests()
    {
        _service = new NoticeService(_repository, _uow, new FixedCompanyContext());
    }

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651")]
    public async Task Create_ByAnyUser_SavesWithTheSignedInAuthorAndCompany_AndCanEdit()
    {
        var notice = await _service.CreateAsync(new(" Hello ", "Body"), Me, "kim", None);

        notice.Should().BeEquivalentTo(new { Title = "Hello", Body = "Body", AuthorUserId = Me, Pinned = false, CanEdit = true, Version = 1 });
        _repository.Notices.Should().ContainSingle().Which.CompanyId.Should().Be(1);
        _uow.Commits.Should().Be(1);
    }

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651")]
    public async Task Get_NoticeOfAnotherCompany_Throws404CommonE006()
    {
        var id = _repository.Add(Other, companyId: 2);

        var act = () => _service.GetAsync(id, Me, None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("Common-E-006");
    }

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-651")]
    public async Task Get_AnotherUsersNotice_CanEditIsFalse_AndCommentsKeepTheirOwnCanEdit()
    {
        var id = _repository.Add(Other);
        await _service.AddCommentAsync(id, new("mine"), Me, "kim", None);
        await _service.AddCommentAsync(id, new("theirs"), Other, "lee", None);

        var notice = await _service.GetAsync(id, Me, None);

        notice.CanEdit.Should().BeFalse();
        notice.Comments.Select(c => (c.Body, c.CanEdit)).Should().Equal(("mine", true), ("theirs", false));
    }

    [Fact, Trait("Id", "BC-UT-651"), Trait("Rule", "BC-BR-654")]
    public async Task List_ClampsThePage_AndReturnsTheTotal()
    {
        _repository.Add(Me);
        _repository.Add(Me);

        var list = await _service.ListAsync(new NoticeListQuery { Page = 0, PageSize = 9999 }, None);

        list.Total.Should().Be(2);
        _repository.LastPage.Should().Be((0, NoticeRoutes.MaxPageSize));
    }

    [Fact, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    public async Task Create_MissingTitleAndBody_Throws400WithBothFieldErrors_AndSavesNothing()
    {
        var act = () => _service.CreateAsync(new("  ", null), Me, "kim", None);

        var error = (await act.Should().ThrowAsync<RowErrorsException>()).Which;
        error.Code.Should().Be("Validation.Required");
        error.Errors.Should().BeEquivalentTo(
            [
                new NoticeFieldErrorDto(0, "title", "  ", "Validation.Required", []),
                new NoticeFieldErrorDto(0, "body", null, "Validation.Required", []),
            ],
            o => o.WithStrictOrdering().RespectingRuntimeTypes());
        _repository.Notices.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-652"), Trait("Rule", "BC-BR-652")]
    public async Task Update_TitleOver200_Throws400MaxLength()
    {
        var id = _repository.Add(Me);
        var title = new string('a', 201);

        var act = () => _service.UpdateAsync(id, new(title, "b", 1), Me, "kim", None);

        var error = (await act.Should().ThrowAsync<RowErrorsException>()).Which;
        error.Code.Should().Be("Validation.MaxLength");
        error.Args.Should().Equal(200);
        error.Errors.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Column = "title", Value = title, Reason = "Validation.MaxLength" });
    }

    [Fact, Trait("Id", "BC-UT-653"), Trait("Rule", "BC-BR-653")]
    public async Task UpdateAndDelete_AnotherUsersNotice_Throw403BcE651_AndChangeNothing()
    {
        var id = _repository.Add(Other);

        var update = () => _service.UpdateAsync(id, new("New", "New", 1), Me, "kim", None);
        var delete = () => _service.DeleteAsync(id, 1, Me, None);

        (await update.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("BC-E-651");
        (await delete.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("BC-E-651");
        _repository.Notices.Should().ContainSingle().Which.Title.Should().Be("Title");
    }

    [Fact, Trait("Id", "BC-UT-653"), Trait("Rule", "BC-BR-653")]
    public async Task Update_OwnNotice_SavesAndRaisesTheVersion()
    {
        var id = _repository.Add(Me);

        var saved = await _service.UpdateAsync(id, new(" New ", "Text", 1), Me, "kim", None);

        saved.Should().BeEquivalentTo(new { Title = "New", Body = "Text", Version = 2, CanEdit = true });
    }

    [Fact, Trait("Id", "BC-UT-653"), Trait("Rule", "BC-BR-653")]
    public async Task Delete_OwnNotice_RemovesItWithItsComments()
    {
        var id = _repository.Add(Me);
        await _service.AddCommentAsync(id, new("c"), Other, "lee", None);

        await _service.DeleteAsync(id, 1, Me, None);

        _repository.Notices.Should().BeEmpty();
        _repository.Comments.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    public async Task Pin_ByAFullAccessUserWhoIsNotTheAuthor_PinsAndRaisesTheVersion()
    {
        var id = _repository.Add(Other);

        var pinned = await _service.PinAsync(id, new(true, 1), Me, true, "kim", None);
        var unpinned = await _service.PinAsync(id, new(false, 2), Me, true, "kim", None);

        pinned.Should().BeEquivalentTo(new { Pinned = true, Version = 2, CanEdit = false });
        unpinned.Should().BeEquivalentTo(new { Pinned = false, Version = 3 });
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    public async Task Pin_ByTheAuthorWithoutFullAccess_Throws403CommonE007_AndKeepsTheFlag()
    {
        var id = _repository.Add(Me);

        var act = () => _service.PinAsync(id, new(true, 1), Me, false, "kim", None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("Common-E-007");
        _repository.Notices.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Pinned = false, Version = 1 });
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654"), Trait("Rule", "BC-BR-656")]
    public async Task Pin_StaleVersion_Throws409_AndANoticeOfAnotherCompany_Throws404()
    {
        var mine = _repository.Add(Me);
        var foreign = _repository.Add(Other, companyId: 2);

        var stale = () => _service.PinAsync(mine, new(true, 9), Me, true, "kim", None);
        var elsewhere = () => _service.PinAsync(foreign, new(true, 1), Me, true, "kim", None);

        await stale.Should().ThrowAsync<ConcurrencyException>();
        (await elsewhere.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("Common-E-006");
        _repository.Notices.Should().OnlyContain(n => !n.Pinned);
    }

    [Fact, Trait("Id", "BC-UT-654"), Trait("Rule", "BC-BR-654")]
    public async Task CreateAndUpdate_NeverChangeThePinnedFlag()
    {
        var created = await _service.CreateAsync(new("T", "B"), Me, "kim", None);
        var id = _repository.Add(Me, pinned: true);

        var updated = await _service.UpdateAsync(id, new("T2", "B", 1), Me, "kim", None);

        created.Pinned.Should().BeFalse("a new notice is pinned only through the pin request");
        (updated.Pinned, updated.Title, updated.Version).Should().Be((true, "T2", 2));
    }

    [Fact, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-655")]
    public async Task Comment_AnyUserWrites_OnlyTheAuthorChangesOrDeletes()
    {
        var id = _repository.Add(Other);
        var comment = await _service.AddCommentAsync(id, new("first"), Me, "kim", None);

        var otherUpdate = () => _service.UpdateCommentAsync(comment.Id, new("x", 1), Other, "lee", None);
        var otherDelete = () => _service.DeleteCommentAsync(comment.Id, 1, Other, None);
        (await otherUpdate.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("BC-E-651");
        (await otherDelete.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("BC-E-651");

        var saved = await _service.UpdateCommentAsync(comment.Id, new("second", 1), Me, "kim", None);
        saved.Should().BeEquivalentTo(new { Body = "second", Version = 2, CanEdit = true, AuthorUserId = Me });
        await _service.DeleteCommentAsync(comment.Id, 2, Me, None);
        _repository.Comments.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-655"), Trait("Rule", "BC-BR-655")]
    public async Task Comment_Over1000OrOnANoticeOfAnotherCompany_IsRefused()
    {
        var mine = _repository.Add(Me);
        var foreign = _repository.Add(Other, companyId: 2);

        var tooLong = () => _service.AddCommentAsync(mine, new(new string('x', 1001)), Me, "kim", None);
        var elsewhere = () => _service.AddCommentAsync(foreign, new("hi"), Me, "kim", None);

        (await tooLong.Should().ThrowAsync<RowErrorsException>()).Which.Code.Should().Be("Validation.MaxLength");
        (await elsewhere.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("Common-E-006");
        _repository.Comments.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-656"), Trait("Rule", "BC-BR-656")]
    public async Task StaleVersion_Throws409_ForNoticeAndComment()
    {
        var id = _repository.Add(Me);
        var comment = await _service.AddCommentAsync(id, new("c"), Me, "kim", None);
        await _service.UpdateAsync(id, new("T2", "B", 1), Me, "kim", None);

        var update = () => _service.UpdateAsync(id, new("T3", "B", 1), Me, "kim", None);
        var delete = () => _service.DeleteAsync(id, 1, Me, None);
        var updateComment = () => _service.UpdateCommentAsync(comment.Id, new("x", 9), Me, "kim", None);
        var deleteComment = () => _service.DeleteCommentAsync(comment.Id, 9, Me, None);

        await update.Should().ThrowAsync<ConcurrencyException>();
        await delete.Should().ThrowAsync<ConcurrencyException>();
        await updateComment.Should().ThrowAsync<ConcurrencyException>();
        await deleteComment.Should().ThrowAsync<ConcurrencyException>();
        _repository.Notices.Should().ContainSingle().Which.Title.Should().Be("T2");
    }

    /// <summary>Notices and comments in memory, kept per company like the SQL.</summary>
    private sealed class FakeNoticeRepository : INoticeRepository
    {
        public sealed record StoredNotice(long Id, long CompanyId, string Title, string Body, long AuthorUserId, bool Pinned, int Version);

        public sealed record StoredComment(long Id, long CompanyId, long NoticeId, string Body, long AuthorUserId, int Version);

        private static readonly DateTimeOffset At = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
        private long _nextId = 100;

        public List<StoredNotice> Notices { get; } = [];

        public List<StoredComment> Comments { get; } = [];

        public (int Offset, int Limit)? LastPage { get; private set; }

        public long Add(long author, long companyId = 1, bool pinned = false)
        {
            var id = ++_nextId;
            Notices.Add(new(id, companyId, "Title", "Body", author, pinned, 1));
            return id;
        }

        public Task<IReadOnlyList<NoticeListItemDto>> ListAsync(int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            LastPage = (offset, limit);
            return Task.FromResult<IReadOnlyList<NoticeListItemDto>>(Notices.Where(n => n.CompanyId == companyId)
                .Select(n => new NoticeListItemDto(n.Id, n.Title, "u" + n.AuthorUserId, At, 0, n.Pinned)).Skip(offset).Take(limit).ToList());
        }

        public Task<int> CountAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Notices.Count(n => n.CompanyId == companyId));

        public Task<NoticeRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Notices.Where(n => n.Id == id && n.CompanyId == companyId)
                .Select(n => new NoticeRow(n.Id, n.Title, n.Body, n.AuthorUserId, "u" + n.AuthorUserId, n.Pinned, n.Version, At, "t", At, "t"))
                .SingleOrDefault());

        public Task<IReadOnlyList<NoticeCommentRow>> ListCommentsAsync(long noticeId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NoticeCommentRow>>(Comments.Where(c => c.NoticeId == noticeId && c.CompanyId == companyId)
                .OrderBy(c => c.Id).Select(ToRow).ToList());

        public Task<long> InsertAsync(
            NoticeContent content, long authorUserId, string createdBy, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken)
        {
            var id = ++_nextId;
            Notices.Add(new(id, companyId, content.Title, content.Body, authorUserId, false, 1));
            return Task.FromResult(id);
        }

        public Task<bool> UpdateAsync(
            long id, NoticeContent content, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken) =>
            Change(id, companyId, expectedVersion, n => n with { Title = content.Title, Body = content.Body });

        public Task<bool> UpdatePinAsync(
            long id, bool pinned, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken) =>
            Change(id, companyId, expectedVersion, n => n with { Pinned = pinned });

        private Task<bool> Change(long id, long companyId, int expectedVersion, Func<StoredNotice, StoredNotice> change)
        {
            var index = Notices.FindIndex(n => n.Id == id && n.CompanyId == companyId && n.Version == expectedVersion);
            if (index < 0)
            {
                return Task.FromResult(false);
            }
            Notices[index] = change(Notices[index]) with { Version = expectedVersion + 1 };
            return Task.FromResult(true);
        }

        public Task<bool> DeleteAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            var removed = Notices.RemoveAll(n => n.Id == id && n.CompanyId == companyId && n.Version == expectedVersion) == 1;
            if (removed)
            {
                Comments.RemoveAll(c => c.NoticeId == id);
            }
            return Task.FromResult(removed);
        }

        public Task<NoticeCommentRow?> FindCommentAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Comments.Where(c => c.Id == id && c.CompanyId == companyId).Select(ToRow).SingleOrDefault());

        public Task<long> InsertCommentAsync(
            long noticeId, string body, long authorUserId, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            var id = ++_nextId;
            Comments.Add(new(id, companyId, noticeId, body, authorUserId, 1));
            return Task.FromResult(id);
        }

        public Task<bool> UpdateCommentAsync(
            long id, string body, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            var index = Comments.FindIndex(c => c.Id == id && c.CompanyId == companyId && c.Version == expectedVersion);
            if (index < 0)
            {
                return Task.FromResult(false);
            }
            Comments[index] = Comments[index] with { Body = body, Version = expectedVersion + 1 };
            return Task.FromResult(true);
        }

        public Task<bool> DeleteCommentAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Comments.RemoveAll(c => c.Id == id && c.CompanyId == companyId && c.Version == expectedVersion) == 1);

        private static NoticeCommentRow ToRow(StoredComment c) =>
            new(c.Id, c.NoticeId, c.Body, c.AuthorUserId, "u" + c.AuthorUserId, c.Version, At, "t", At, "t");
    }
}
