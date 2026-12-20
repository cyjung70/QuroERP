using System.Data;
using Dapper;
using QuroErp.Application.Bc.Notices;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Domain.Bc.Notices;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Notices;

internal sealed class NoticeRepository : INoticeRepository
{
    // The author's name is the user name, or the login id when it has none; an inactive user's name still shows
    private const string SelectList = """
        SELECT n.id, n.title, coalesce(nullif(u.username, ''), u.userid) AS author_name, n.created_at,
               (SELECT count(*) FROM bc_notice_comment c WHERE c.company_id = @CompanyId AND c.notice_id = n.id)::int AS comment_count,
               n.pinned
        FROM bc_notice n
        JOIN sys_app_user u ON u.company_id = @CompanyId AND u.id = n.author_user_id
        WHERE n.company_id = @CompanyId
        ORDER BY n.pinned DESC, n.created_at DESC, n.id DESC
        OFFSET @Offset LIMIT @Limit
        """;

    private const string Count = "SELECT count(*)::int FROM bc_notice WHERE company_id = @CompanyId";

    private const string SelectById = """
        SELECT n.id, n.title, n.body, n.author_user_id, coalesce(nullif(u.username, ''), u.userid) AS author_name, n.pinned, n.version,
               n.created_at, n.created_by, n.updated_at, n.updated_by
        FROM bc_notice n
        JOIN sys_app_user u ON u.company_id = @CompanyId AND u.id = n.author_user_id
        WHERE n.company_id = @CompanyId AND n.id = @Id
        """;

    private const string LockById = SelectById + " FOR UPDATE OF n";

    private const string Insert = """
        INSERT INTO bc_notice (company_id, title, body, author_user_id, created_by, updated_by)
        VALUES (@CompanyId, @Title, @Body, @AuthorUserId, @CreatedBy, @CreatedBy)
        RETURNING id
        """;

    private const string Update = """
        UPDATE bc_notice
        SET title = @Title, body = @Body, version = version + 1, updated_at = now(), updated_by = @UpdatedBy
        WHERE company_id = @CompanyId AND id = @Id AND version = @ExpectedVersion
        """;

    private const string UpdatePin = """
        UPDATE bc_notice
        SET pinned = @Pinned, version = version + 1, updated_at = now(), updated_by = @UpdatedBy
        WHERE company_id = @CompanyId AND id = @Id AND version = @ExpectedVersion
        """;

    private const string Delete = "DELETE FROM bc_notice WHERE company_id = @CompanyId AND id = @Id AND version = @ExpectedVersion";

    private const string CommentColumns = """
        SELECT c.id, c.notice_id, c.body, c.author_user_id, coalesce(nullif(u.username, ''), u.userid) AS author_name, c.version,
               c.created_at, c.created_by, c.updated_at, c.updated_by
        FROM bc_notice_comment c
        JOIN sys_app_user u ON u.company_id = @CompanyId AND u.id = c.author_user_id
        WHERE c.company_id = @CompanyId
        """;

    private const string SelectComments = CommentColumns + " AND c.notice_id = @NoticeId ORDER BY c.created_at, c.id";

    private const string SelectCommentById = CommentColumns + " AND c.id = @Id";

    private const string LockCommentById = SelectCommentById + " FOR UPDATE OF c";

    private const string InsertComment = """
        INSERT INTO bc_notice_comment (company_id, notice_id, body, author_user_id, created_by, updated_by)
        VALUES (@CompanyId, @NoticeId, @Body, @AuthorUserId, @CreatedBy, @CreatedBy)
        RETURNING id
        """;

    private const string UpdateComment = """
        UPDATE bc_notice_comment
        SET body = @Body, version = version + 1, updated_at = now(), updated_by = @UpdatedBy
        WHERE company_id = @CompanyId AND id = @Id AND version = @ExpectedVersion
        """;

    private const string DeleteComment =
        "DELETE FROM bc_notice_comment WHERE company_id = @CompanyId AND id = @Id AND version = @ExpectedVersion";

    public async Task<IReadOnlyList<NoticeListItemDto>> ListAsync(
        int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<ListRow>(CompanySql.Command(
            SelectList, companyId, new { Offset = offset, Limit = limit }, transaction, cancellationToken)))
        .Select(r => new NoticeListItemDto(r.Id, r.Title, r.AuthorName, Utc(r.CreatedAt), r.CommentCount, r.Pinned))
        .ToList();

    public Task<int> CountAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<int>(CompanySql.Command(Count, companyId, null, transaction, cancellationToken));

    public async Task<NoticeRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<NoticeDbRow>(CompanySql.Command(
            forUpdate ? LockById : SelectById, companyId, new { Id = id }, transaction, cancellationToken));
        return row is null
            ? null
            : new NoticeRow(
                row.Id, row.Title, row.Body, row.AuthorUserId, row.AuthorName, row.Pinned, row.Version, Utc(row.CreatedAt), row.CreatedBy,
                Utc(row.UpdatedAt), row.UpdatedBy);
    }

    public async Task<IReadOnlyList<NoticeCommentRow>> ListCommentsAsync(
        long noticeId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CommentDbRow>(CompanySql.Command(
            SelectComments, companyId, new { NoticeId = noticeId }, transaction, cancellationToken)))
        .Select(ToRow)
        .ToList();

    public Task<long> InsertAsync(
        NoticeContent content, long authorUserId, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            Insert,
            companyId,
            new { content.Title, content.Body, AuthorUserId = authorUserId, CreatedBy = createdBy },
            transaction,
            cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, NoticeContent content, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new { Id = id, content.Title, content.Body, ExpectedVersion = expectedVersion, UpdatedBy = updatedBy },
            transaction,
            cancellationToken)) == 1;

    public async Task<bool> UpdatePinAsync(
        long id, bool pinned, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdatePin,
            companyId,
            new { Id = id, Pinned = pinned, ExpectedVersion = expectedVersion, UpdatedBy = updatedBy },
            transaction,
            cancellationToken)) == 1;

    public async Task<bool> DeleteAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, ExpectedVersion = expectedVersion }, transaction, cancellationToken)) == 1;

    public async Task<NoticeCommentRow?> FindCommentAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<CommentDbRow>(CompanySql.Command(
            forUpdate ? LockCommentById : SelectCommentById, companyId, new { Id = id }, transaction, cancellationToken));
        return row is null ? null : ToRow(row);
    }

    public Task<long> InsertCommentAsync(
        long noticeId, string body, long authorUserId, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertComment,
            companyId,
            new { NoticeId = noticeId, Body = body, AuthorUserId = authorUserId, CreatedBy = createdBy },
            transaction,
            cancellationToken));

    public async Task<bool> UpdateCommentAsync(
        long id, string body, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateComment,
            companyId,
            new { Id = id, Body = body, ExpectedVersion = expectedVersion, UpdatedBy = updatedBy },
            transaction,
            cancellationToken)) == 1;

    public async Task<bool> DeleteCommentAsync(
        long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            DeleteComment, companyId, new { Id = id, ExpectedVersion = expectedVersion }, transaction, cancellationToken)) == 1;

    private static NoticeCommentRow ToRow(CommentDbRow r) =>
        new(r.Id, r.NoticeId, r.Body, r.AuthorUserId, r.AuthorName, r.Version, Utc(r.CreatedAt), r.CreatedBy, Utc(r.UpdatedAt), r.UpdatedBy);

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not turn it into a DateTimeOffset
    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class ListRow
    {
        public long Id { get; init; }

        public string Title { get; init; } = "";

        public string AuthorName { get; init; } = "";

        public DateTime CreatedAt { get; init; }

        public int CommentCount { get; init; }

        public bool Pinned { get; init; }
    }

    private sealed class NoticeDbRow
    {
        public long Id { get; init; }

        public string Title { get; init; } = "";

        public string Body { get; init; } = "";

        public long AuthorUserId { get; init; }

        public string AuthorName { get; init; } = "";

        public bool Pinned { get; init; }

        public int Version { get; init; }

        public DateTime CreatedAt { get; init; }

        public string CreatedBy { get; init; } = "";

        public DateTime UpdatedAt { get; init; }

        public string UpdatedBy { get; init; } = "";
    }

    private sealed class CommentDbRow
    {
        public long Id { get; init; }

        public long NoticeId { get; init; }

        public string Body { get; init; } = "";

        public long AuthorUserId { get; init; }

        public string AuthorName { get; init; } = "";

        public int Version { get; init; }

        public DateTime CreatedAt { get; init; }

        public string CreatedBy { get; init; } = "";

        public DateTime UpdatedAt { get; init; }

        public string UpdatedBy { get; init; } = "";
    }
}
