using System.Data;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Domain.Bc.Notices;

namespace QuroErp.Application.Bc.Notices;

/// <summary>A stored notice (bc_notice) with the author's name.</summary>
public sealed record NoticeRow(
    long Id, string Title, string Body, long AuthorUserId, string AuthorName, bool Pinned, int Version, DateTimeOffset CreatedAt,
    string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy);

/// <summary>A stored comment (bc_notice_comment) with the author's name.</summary>
public sealed record NoticeCommentRow(
    long Id, long NoticeId, string Body, long AuthorUserId, string AuthorName, int Version, DateTimeOffset CreatedAt, string CreatedBy,
    DateTimeOffset UpdatedAt, string UpdatedBy);

/// <summary>
/// Notices and their comments (bc_notice, bc_notice_comment, notice-board.md 1). Every method reads and writes only the given
/// company; another company's id is "not found" (BC-BR-651).
/// </summary>
public interface INoticeRepository
{
    /// <summary>Pinned first, then the newest (BC-BR-654), from <paramref name="offset"/>, at most <paramref name="limit"/> rows.</summary>
    Task<IReadOnlyList<NoticeListItemDto>> ListAsync(int offset, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The number of notices of the company.</summary>
    Task<int> CountAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>null when the notice does not exist in the company.</returns>
    /// <param name="forUpdate">Locks the row.</param>
    Task<NoticeRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>The comments of the notice, oldest first.</summary>
    Task<IReadOnlyList<NoticeCommentRow>> ListCommentsAsync(long noticeId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new notice id.</returns>
    Task<long> InsertAsync(
        NoticeContent content, long authorUserId, string createdBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Changes the title and body; the pinned flag stays (BC-BR-654).</summary>
    /// <returns>false when the notice is missing or its version is not <paramref name="expectedVersion"/>.</returns>
    Task<bool> UpdateAsync(
        long id, NoticeContent content, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Changes only the pinned flag, with the next version (BC-BR-654, BC-BR-656).</summary>
    /// <returns>false when the notice is missing or its version is not <paramref name="expectedVersion"/>.</returns>
    Task<bool> UpdatePinAsync(
        long id, bool pinned, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Deletes the notice; its comments go with it (ON DELETE CASCADE).</summary>
    /// <returns>false when the notice is missing or its version is not <paramref name="expectedVersion"/>.</returns>
    Task<bool> DeleteAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>null when the comment does not exist in the company.</returns>
    /// <param name="forUpdate">Locks the row.</param>
    Task<NoticeCommentRow?> FindCommentAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>The new comment id.</returns>
    Task<long> InsertCommentAsync(
        long noticeId, string body, long authorUserId, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>false when the comment is missing or its version is not <paramref name="expectedVersion"/>.</returns>
    Task<bool> UpdateCommentAsync(
        long id, string body, int expectedVersion, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>false when the comment is missing or its version is not <paramref name="expectedVersion"/>.</returns>
    Task<bool> DeleteCommentAsync(long id, int expectedVersion, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
