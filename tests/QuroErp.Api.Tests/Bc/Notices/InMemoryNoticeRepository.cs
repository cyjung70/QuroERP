using System.Data;
using QuroErp.Application.Bc.Notices;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Domain.Bc.Notices;

namespace QuroErp.Api.Tests.Bc.Notices;

/// <summary>
/// Notices and comments in memory, kept per company and version like the SQL; the SQL itself is covered by the repository tests on
/// real PostgreSQL. Authors are named "user {id}".
/// </summary>
public sealed class InMemoryNoticeRepository : INoticeRepository
{
    public sealed record StoredNotice(long Id, long CompanyId, string Title, string Body, long AuthorUserId, bool Pinned, int Version, DateTimeOffset CreatedAt);

    public sealed record StoredComment(long Id, long CompanyId, long NoticeId, string Body, long AuthorUserId, int Version);

    private static readonly DateTimeOffset Start = new(2026, 12, 16, 0, 0, 0, TimeSpan.Zero);
    private readonly Lock _lock = new();
    private long _nextId = 500;

    public List<StoredNotice> Notices { get; } = [];

    public List<StoredComment> Comments { get; } = [];

    /// <summary>Adds a notice directly, as another user or company would have written it.</summary>
    public long Add(long authorUserId, long companyId, bool pinned = false, string title = "Title")
    {
        lock (_lock)
        {
            var id = ++_nextId;
            Notices.Add(new(id, companyId, title, "Body", authorUserId, pinned, 1, Start.AddMinutes(id)));
            return id;
        }
    }

    public Task<IReadOnlyList<NoticeListItemDto>> ListAsync(int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<NoticeListItemDto>>(Notices.Where(n => n.CompanyId == companyId)
                .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.CreatedAt)
                .Select(n => new NoticeListItemDto(n.Id, n.Title, Name(n.AuthorUserId), n.CreatedAt, Comments.Count(c => c.NoticeId == n.Id), n.Pinned))
                .Skip(offset).Take(limit).ToList());
        }
    }

    public Task<int> CountAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(Notices.Count(n => n.CompanyId == companyId));
        }
    }

    public Task<NoticeRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(Notices.Where(n => n.Id == id && n.CompanyId == companyId)
                .Select(n => new NoticeRow(
                    n.Id, n.Title, n.Body, n.AuthorUserId, Name(n.AuthorUserId), n.Pinned, n.Version, n.CreatedAt, "t", n.CreatedAt, "t"))
                .SingleOrDefault());
        }
    }

    public Task<IReadOnlyList<NoticeCommentRow>> ListCommentsAsync(long noticeId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<NoticeCommentRow>>(
                Comments.Where(c => c.NoticeId == noticeId && c.CompanyId == companyId).OrderBy(c => c.Id).Select(ToRow).ToList());
        }
    }

    public Task<long> InsertAsync(
        NoticeContent content, long authorUserId, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var id = ++_nextId;
            Notices.Add(new(id, companyId, content.Title, content.Body, authorUserId, false, 1, Start.AddMinutes(id)));
            return Task.FromResult(id);
        }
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
        lock (_lock)
        {
            var index = Notices.FindIndex(n => n.Id == id && n.CompanyId == companyId && n.Version == expectedVersion);
            if (index < 0)
            {
                return Task.FromResult(false);
            }
            Notices[index] = change(Notices[index]) with { Version = expectedVersion + 1 };
            return Task.FromResult(true);
        }
    }

    public Task<bool> DeleteAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var removed = Notices.RemoveAll(n => n.Id == id && n.CompanyId == companyId && n.Version == expectedVersion) == 1;
            if (removed)
            {
                Comments.RemoveAll(c => c.NoticeId == id);
            }
            return Task.FromResult(removed);
        }
    }

    public Task<NoticeCommentRow?> FindCommentAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(Comments.Where(c => c.Id == id && c.CompanyId == companyId).Select(ToRow).SingleOrDefault());
        }
    }

    public Task<long> InsertCommentAsync(
        long noticeId, string body, long authorUserId, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var id = ++_nextId;
            Comments.Add(new(id, companyId, noticeId, body, authorUserId, 1));
            return Task.FromResult(id);
        }
    }

    public Task<bool> UpdateCommentAsync(
        long id, string body, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var index = Comments.FindIndex(c => c.Id == id && c.CompanyId == companyId && c.Version == expectedVersion);
            if (index < 0)
            {
                return Task.FromResult(false);
            }
            Comments[index] = Comments[index] with { Body = body, Version = expectedVersion + 1 };
            return Task.FromResult(true);
        }
    }

    public Task<bool> DeleteCommentAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return Task.FromResult(Comments.RemoveAll(c => c.Id == id && c.CompanyId == companyId && c.Version == expectedVersion) == 1);
        }
    }

    private static string Name(long userId) => $"user {userId}";

    private static NoticeCommentRow ToRow(StoredComment c) =>
        new(c.Id, c.NoticeId, c.Body, c.AuthorUserId, Name(c.AuthorUserId), c.Version, Start, "t", Start, "t");
}
