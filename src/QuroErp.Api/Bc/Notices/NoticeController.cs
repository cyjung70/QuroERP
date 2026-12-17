using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Bc.Notices;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Bc.Notices;

/// <summary>
/// The notice board (notice-board.md 3, BC-BR-651~656). Like my profile, it checks no menu permission: every signed-in user reads,
/// writes notices and comments, and the service lets only the author change or delete them (403 BC-E-651). The user is taken from
/// the token, never from the route or body. Pinning has its own route and needs Full Access on the company menu, not authorship
/// (BC-BR-654, 403 Common-E-007).
/// </summary>
[ApiController, Authorize(Policy = AuthenticationSetup.UserPolicy)]
public sealed class NoticeController(NoticeService service, IAuthorizationService authorization) : ControllerBase
{
    private const string PinScreen = ScreenPolicy.Prefix + ScreenPaths.Company;

    /// <summary>200 with a page of notices: pinned first, then the newest.</summary>
    [HttpGet(NoticeRoutes.Base)]
    public Task<NoticeListDto> List([FromQuery] NoticeListQuery query, CancellationToken cancellationToken) =>
        service.ListAsync(query, cancellationToken);

    /// <summary>200 with the notice, its comments and canEdit. 404 Common-E-006.</summary>
    [HttpGet(NoticeRoutes.ById)]
    public Task<NoticeDto> Get(long id, CancellationToken cancellationToken) =>
        service.GetAsync(id, User.GetAppUserId(), cancellationToken);

    /// <summary>201 with the new notice and its Location (api.md "신규"). 400 with field errors.</summary>
    [HttpPost(NoticeRoutes.Base)]
    public async Task<ActionResult<NoticeDto>> Create(CreateNoticeRequest request, CancellationToken cancellationToken)
    {
        var notice = await service.CreateAsync(request, User.GetAppUserId(), User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = notice.Id }, notice);
    }

    /// <summary>200 with the saved notice (title and body). 400, 403 BC-E-651, 404 Common-E-006, 409 Common-E-004.</summary>
    [HttpPut(NoticeRoutes.ById)]
    public Task<NoticeDto> Update(long id, UpdateNoticeRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, User.GetAppUserId(), User.Identity!.Name!, cancellationToken);

    /// <summary>200 with the notice pinned or unpinned. 403 Common-E-007 without the company menu, 404 Common-E-006, 409 Common-E-004.</summary>
    [HttpPut(NoticeRoutes.Pin)]
    public async Task<NoticeDto> Pin(long id, PinNoticeRequest request, CancellationToken cancellationToken) =>
        await service.PinAsync(id, request, User.GetAppUserId(), await CanPinAsync(), User.Identity!.Name!, cancellationToken);

    /// <summary>204. Deletes the notice and its comments. 403 BC-E-651, 404 Common-E-006, 409 Common-E-004.</summary>
    [HttpDelete(NoticeRoutes.ById)]
    public async Task<IActionResult> Delete(long id, [FromQuery] int version, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, version, User.GetAppUserId(), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// 201 with the new comment. A comment has no GET of its own, so Location is the notice that shows it. 400 with field errors,
    /// 404 Common-E-006 for the notice.
    /// </summary>
    [HttpPost(NoticeRoutes.Comments)]
    public async Task<ActionResult<NoticeCommentDto>> AddComment(long id, CreateNoticeCommentRequest request, CancellationToken cancellationToken)
    {
        var comment = await service.AddCommentAsync(id, request, User.GetAppUserId(), User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id }, comment);
    }

    /// <summary>200 with the saved comment. 400, 403 BC-E-651, 404 Common-E-006, 409 Common-E-004.</summary>
    [HttpPut(NoticeRoutes.CommentById)]
    public Task<NoticeCommentDto> UpdateComment(long id, UpdateNoticeCommentRequest request, CancellationToken cancellationToken) =>
        service.UpdateCommentAsync(id, request, User.GetAppUserId(), User.Identity!.Name!, cancellationToken);

    /// <summary>204. 403 BC-E-651, 404 Common-E-006, 409 Common-E-004.</summary>
    [HttpDelete(NoticeRoutes.CommentById)]
    public async Task<IActionResult> DeleteComment(long id, [FromQuery] int version, CancellationToken cancellationToken)
    {
        await service.DeleteCommentAsync(id, version, User.GetAppUserId(), cancellationToken);
        return NoContent();
    }

    // BC-BR-654: Full Access on the company menu. Without a request resource the screen policy asks for Full Access
    private async Task<bool> CanPinAsync() => (await authorization.AuthorizeAsync(User, null, PinScreen)).Succeeded;
}
