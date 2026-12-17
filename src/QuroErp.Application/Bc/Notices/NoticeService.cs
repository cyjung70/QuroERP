using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Contracts.Common;
using QuroErp.Domain.Bc.Notices;
using QuroErp.Validation;

namespace QuroErp.Application.Bc.Notices;

/// <summary>
/// The notice board (notice-board.md, BC-BR-651~656). Every signed-in user reads notices and writes notices and comments; only
/// the author changes or deletes them. The caller passes the signed-in user, never one from the request, and whether that user has
/// Full Access on the company menu (the pinned flag, BC-BR-654).
/// </summary>
public sealed class NoticeService(INoticeRepository notices, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
{
    /// <summary>The notice or comment does not exist in the company (BC-BR-651). Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    public async Task<NoticeListDto> ListAsync(NoticeListQuery query, CancellationToken cancellationToken)
    {
        var size = Math.Clamp(query.PageSize, 1, NoticeRoutes.MaxPageSize);
        var page = Math.Max(query.Page, 1);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var items = await notices.ListAsync((page - 1) * size, size, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var total = await notices.CountAsync(companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new NoticeListDto(items, total);
    }

    /// <summary>The notice, its comments and whether the user may change it.</summary>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<NoticeDto> GetAsync(long id, long appUserId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var notice = await ReadAsync(id, appUserId, uow, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return notice;
    }

    /// <summary>Writes a notice of the signed-in user, not pinned (BC-BR-654), and returns it.</summary>
    /// <exception cref="RowErrorsException">400 with the field errors (BC-BR-652).</exception>
    public async Task<NoticeDto> CreateAsync(
        CreateNoticeRequest request, long appUserId, string createdBy, CancellationToken cancellationToken)
    {
        var content = Validate(request.Title, request.Body);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var id = await notices.InsertAsync(content, appUserId, createdBy, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var saved = await ReadAsync(id, appUserId, uow, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return saved;
    }

    /// <summary>Changes the title and body of the user's own notice and returns it; the pinned flag stays (BC-BR-653, BC-BR-654).</summary>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    /// <exception cref="ForbiddenException">BC-E-651 for another user's notice.</exception>
    /// <exception cref="RowErrorsException">400 with the field errors (BC-BR-652).</exception>
    /// <exception cref="ConcurrencyException">409 when the version is not the stored one (BC-BR-656).</exception>
    public async Task<NoticeDto> UpdateAsync(
        long id, UpdateNoticeRequest request, long appUserId, string updatedBy, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var current = await notices.FindAsync(id, true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        EnsureAuthor(current.AuthorUserId, appUserId);
        var content = Validate(request.Title, request.Body);
        if (current.Version != request.Version
            || !await notices.UpdateAsync(id, content, request.Version, updatedBy, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var saved = await ReadAsync(id, appUserId, uow, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return saved;
    }

    /// <summary>
    /// Pins or unpins a notice of the company and returns it (BC-BR-654). Any user with Full Access on the company menu may, also on
    /// another user's notice: pinning is the exception to the author rule (BC-BR-653).
    /// </summary>
    /// <param name="canPin">The user has Full Access on the company menu.</param>
    /// <exception cref="NotFoundException">Common-E-006 for a notice not in the company.</exception>
    /// <exception cref="ForbiddenException">Common-E-007 without <paramref name="canPin"/>.</exception>
    /// <exception cref="ConcurrencyException">409 when the version is not the stored one (BC-BR-656).</exception>
    public async Task<NoticeDto> PinAsync(
        long id, PinNoticeRequest request, long appUserId, bool canPin, string updatedBy, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var current = await notices.FindAsync(id, true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        if (!canPin)
        {
            throw new ForbiddenException(ProblemCodes.Forbidden);
        }
        if (current.Version != request.Version
            || !await notices.UpdatePinAsync(id, request.Pinned, request.Version, updatedBy, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var saved = await ReadAsync(id, appUserId, uow, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return saved;
    }

    /// <summary>Deletes the user's own notice with its comments (BC-BR-653).</summary>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    /// <exception cref="ForbiddenException">BC-E-651 for another user's notice.</exception>
    /// <exception cref="ConcurrencyException">409 when the version is not the stored one (BC-BR-656).</exception>
    public async Task DeleteAsync(long id, int version, long appUserId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var current = await notices.FindAsync(id, true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        EnsureAuthor(current.AuthorUserId, appUserId);
        if (current.Version != version
            || !await notices.DeleteAsync(id, version, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>Writes a comment of the signed-in user on the notice and returns it (BC-BR-655).</summary>
    /// <exception cref="NotFoundException">Common-E-006 for a notice not in the company.</exception>
    /// <exception cref="RowErrorsException">400 with the field errors.</exception>
    public async Task<NoticeCommentDto> AddCommentAsync(
        long noticeId, CreateNoticeCommentRequest request, long appUserId, string createdBy, CancellationToken cancellationToken)
    {
        var body = ValidateComment(request.Body);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        // Locks the notice so it is not deleted while the comment goes in
        _ = await notices.FindAsync(noticeId, true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, noticeId);
        var id = await notices.InsertCommentAsync(noticeId, body, appUserId, createdBy, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var saved = (await notices.FindCommentAsync(id, false, companyContext.CompanyId, uow.Transaction, cancellationToken))!;
        await uow.CommitAsync(cancellationToken);
        return ToDto(saved, appUserId);
    }

    /// <summary>Changes the user's own comment and returns it (BC-BR-655).</summary>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    /// <exception cref="ForbiddenException">BC-E-651 for another user's comment.</exception>
    /// <exception cref="RowErrorsException">400 with the field errors.</exception>
    /// <exception cref="ConcurrencyException">409 when the version is not the stored one (BC-BR-656).</exception>
    public async Task<NoticeCommentDto> UpdateCommentAsync(
        long id, UpdateNoticeCommentRequest request, long appUserId, string updatedBy, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var current = await notices.FindCommentAsync(id, true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        EnsureAuthor(current.AuthorUserId, appUserId);
        var body = ValidateComment(request.Body);
        if (current.Version != request.Version
            || !await notices.UpdateCommentAsync(id, body, request.Version, updatedBy, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var saved = (await notices.FindCommentAsync(id, false, companyContext.CompanyId, uow.Transaction, cancellationToken))!;
        await uow.CommitAsync(cancellationToken);
        return ToDto(saved, appUserId);
    }

    /// <summary>Deletes the user's own comment (BC-BR-655).</summary>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    /// <exception cref="ForbiddenException">BC-E-651 for another user's comment.</exception>
    /// <exception cref="ConcurrencyException">409 when the version is not the stored one (BC-BR-656).</exception>
    public async Task DeleteCommentAsync(long id, int version, long appUserId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var current = await notices.FindCommentAsync(id, true, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        EnsureAuthor(current.AuthorUserId, appUserId);
        if (current.Version != version
            || !await notices.DeleteCommentAsync(id, version, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await uow.CommitAsync(cancellationToken);
    }

    private async Task<NoticeDto> ReadAsync(long id, long appUserId, IUnitOfWork uow, CancellationToken cancellationToken)
    {
        var notice = await notices.FindAsync(id, false, companyContext.CompanyId, uow.Transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var comments = await notices.ListCommentsAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        return new NoticeDto(
            notice.Id, notice.Title, notice.Body, notice.AuthorUserId, notice.AuthorName, notice.Pinned,
            NoticeRules.IsAuthor(notice.AuthorUserId, appUserId), notice.Version, comments.Select(c => ToDto(c, appUserId)).ToList(),
            notice.CreatedAt, notice.CreatedBy, notice.UpdatedAt, notice.UpdatedBy);
    }

    private static NoticeCommentDto ToDto(NoticeCommentRow c, long appUserId) =>
        new(c.Id, c.NoticeId, c.Body, c.AuthorUserId, c.AuthorName, NoticeRules.IsAuthor(c.AuthorUserId, appUserId), c.Version,
            c.CreatedAt, c.CreatedBy, c.UpdatedAt, c.UpdatedBy);

    private static void EnsureAuthor(long authorUserId, long appUserId)
    {
        if (!NoticeRules.IsAuthor(authorUserId, appUserId))
        {
            throw new ForbiddenException(NoticeRules.NotAuthorCode);
        }
    }

    private static NoticeContent Validate(string? title, string? body)
    {
        var (content, errors) = NoticeRules.Normalize(title, body);
        ThrowIfInvalid(errors, field => field == NoticeRules.TitleField ? title : body);
        return content!;
    }

    private static string ValidateComment(string? body)
    {
        var (normalized, errors) = NoticeRules.NormalizeComment(body);
        ThrowIfInvalid(errors, _ => body);
        return normalized!;
    }

    // BC-BR-683: every field error at once in "errors"; the problem code and args are those of the first error
    private static void ThrowIfInvalid(ValidationResult errors, Func<string, string?> valueOf)
    {
        if (errors.IsValid)
        {
            return;
        }
        var first = errors.Errors[0];
        throw new RowErrorsException(
            first.Code,
            errors.Errors.Select(e => (object)new NoticeFieldErrorDto(e.Row, e.Field, valueOf(e.Field), e.Code, e.Args)).ToList(),
            [.. first.Args]);
    }
}
