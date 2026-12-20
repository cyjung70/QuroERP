using System.Globalization;
using System.Text.Json.Serialization;
using QuroErp.Contracts.Common;

namespace QuroErp.Contracts.Bc.Notices;

/// <summary>
/// Notice board routes (notice-board.md 3). Every signed-in user calls them; no menu permission is checked (BC-BR-651).
/// </summary>
public static class NoticeRoutes
{
    public const string Base = "api/bc/notices";

    public const string ById = Base + "/{id:long}";

    /// <summary>POST: a comment on the notice.</summary>
    public const string Comments = ById + "/comments";

    /// <summary>PUT: the pinned flag only (BC-BR-654).</summary>
    public const string Pin = ById + "/pin";

    public const string CommentBase = "api/bc/notice-comments";

    /// <summary>PUT and DELETE of one comment.</summary>
    public const string CommentById = CommentBase + "/{id:long}";

    /// <summary>Default and largest page size (api.md "기타").</summary>
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 500;

    public static string For(long id) => $"{Base}/{id}";

    public static string List(int page, int pageSize) =>
        string.Create(CultureInfo.InvariantCulture, $"{Base}?page={page}&pageSize={pageSize}");

    /// <summary>DELETE of the notice with the version read (BC-BR-656).</summary>
    public static string Delete(long id, int version) => string.Create(CultureInfo.InvariantCulture, $"{Base}/{id}?version={version}");

    public static string CommentsOf(long noticeId) => $"{Base}/{noticeId}/comments";

    public static string PinOf(long id) => $"{Base}/{id}/pin";

    public static string Comment(long id) => $"{CommentBase}/{id}";

    public static string DeleteComment(long id, int version) =>
        string.Create(CultureInfo.InvariantCulture, $"{CommentBase}/{id}?version={version}");
}

/// <summary>GET {Base}?page=&amp;pageSize=. Pages start at 1.</summary>
public sealed record NoticeListQuery
{
    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = NoticeRoutes.DefaultPageSize;
}

/// <summary>One list row: pinned notices first, then the newest (BC-BR-654).</summary>
/// <param name="AuthorName">The author's user name, or the login id when it has none.</param>
public sealed record NoticeListItemDto(long Id, string Title, string AuthorName, DateTimeOffset CreatedAt, int CommentCount, bool Pinned);

/// <summary>A page of notices and the number of notices of the company.</summary>
public sealed record NoticeListDto(IReadOnlyList<NoticeListItemDto> Items, int Total);

/// <summary>A comment of a notice, oldest first.</summary>
/// <param name="CanEdit">True when the signed-in user wrote it (BC-BR-655).</param>
public sealed record NoticeCommentDto(
    long Id, long NoticeId, string Body, long AuthorUserId, string AuthorName, bool CanEdit, int Version, DateTimeOffset CreatedAt,
    string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy)
    : AuditInfo(CreatedAt, CreatedBy, UpdatedAt, UpdatedBy);

/// <summary>A notice with its comments (GET {Base}/{id}).</summary>
/// <param name="CanEdit">True when the signed-in user wrote it, so the screen turns on change and delete (BC-BR-653).</param>
/// <param name="Version">Sent back on change and delete (BC-BR-656).</param>
public sealed record NoticeDto(
    long Id, string Title, string Body, long AuthorUserId, string AuthorName, bool Pinned, bool CanEdit, int Version,
    IReadOnlyList<NoticeCommentDto> Comments, DateTimeOffset CreatedAt, string CreatedBy, DateTimeOffset UpdatedAt, string UpdatedBy)
    : AuditInfo(CreatedAt, CreatedBy, UpdatedAt, UpdatedBy);

/// <summary>POST body. The author is the signed-in user. A new notice is not pinned: pinning is <see cref="PinNoticeRequest"/> (BC-BR-654).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateNoticeRequest(string? Title, string? Body);

/// <summary>PUT body with the version read (BC-BR-656): title and body only; the pinned flag has its own request (BC-BR-654).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateNoticeRequest(string? Title, string? Body, int Version);

/// <summary>PUT .../pin body with the version read (BC-BR-654, BC-BR-656). Needs Full Access on the company menu, not authorship.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PinNoticeRequest(bool Pinned, int Version);

/// <summary>POST body of a comment. The author is the signed-in user.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateNoticeCommentRequest(string? Body);

/// <summary>PUT body of a comment with the version read (BC-BR-656).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateNoticeCommentRequest(string? Body, int Version);

/// <summary>
/// One field error of a 400 response, in the ProblemDetails extension "errors" (BC-BR-683): row 0 (the header), the field name,
/// the value sent, the resource key and the values of its placeholders.
/// </summary>
public sealed record NoticeFieldErrorDto(int Row, string Column, string? Value, string Reason, IReadOnlyList<object> Args);
