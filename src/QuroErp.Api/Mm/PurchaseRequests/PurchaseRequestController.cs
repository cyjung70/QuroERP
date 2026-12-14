using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mm.PurchaseRequests;

/// <summary>
/// Purchase requests (MM-UC-031). Reading needs the purchase request screen and changes need Full Access on it, checked by the
/// screen path policy (BC-BR-214). Writes answer 409 Common-E-004 when updatedAt is stale.
/// </summary>
[ApiController, Route(PurchaseRequestRoutes.Base)]
public sealed class PurchaseRequestController(PurchaseRequestService service) : ControllerBase
{
    private const string Screen = ScreenPolicy.Prefix + ScreenPaths.PurchaseRequest;

    /// <summary>Newest first, at most 200 rows. Conditions: requester, request date range, status.</summary>
    [HttpGet, Authorize(Policy = Screen)]
    public Task<IReadOnlyList<PurchaseRequestSummaryDto>> Search([FromQuery] PurchaseRequestSearchQuery query, CancellationToken cancellationToken) =>
        service.SearchAsync(query, cancellationToken);

    /// <summary>Header and lines with their ordered quantities. 404 Common-E-006.</summary>
    [HttpGet("{id:long}"), Authorize(Policy = Screen)]
    public Task<PurchaseRequestDto> Get(long id, CancellationToken cancellationToken) => service.GetAsync(id, cancellationToken);

    /// <summary>
    /// 201 with a new OP request and its PR number (MM-BR-551, MM-BR-552). The requester defaults to the signed-in user. 422 MM-E-551,
    /// MM-E-710, BC-E-432, Common-E-005/006.
    /// </summary>
    [HttpPost, Authorize(Policy = Screen)]
    public async Task<ActionResult<PurchaseRequestDto>> Create(SavePurchaseRequestRequest request, CancellationToken cancellationToken)
    {
        var dto = await service.CreateAsync(request, AppUserId(User), User.Identity!.Name!, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = dto.Id }, dto);
    }

    /// <summary>200 with the saved request. 422 MM-E-556 when it is closed or an ordered line is removed or reduced (MM-BR-556).</summary>
    [HttpPut("{id:long}"), Authorize(Policy = Screen)]
    public Task<PurchaseRequestDto> Update(long id, SavePurchaseRequestRequest request, CancellationToken cancellationToken) =>
        service.UpdateAsync(id, request, AppUserId(User), User.Identity!.Name!, cancellationToken);

    /// <summary>204. 422 MM-E-556 when it is closed or has an ordered line.</summary>
    [HttpDelete("{id:long}"), Authorize(Policy = Screen)]
    public async Task<IActionResult> Delete(long id, [FromQuery] DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, updatedAt, cancellationToken);
        return NoContent();
    }

    /// <summary>OP or PO → CL (MM-BR-553). 422 MM-E-556 when it is closed already.</summary>
    [HttpPost("{id:long}/" + PurchaseRequestRoutes.Close), Authorize(Policy = Screen)]
    public Task<PurchaseRequestDto> Close(long id, PurchaseRequestActionRequest request, CancellationToken cancellationToken) =>
        service.CloseAsync(id, request.UpdatedAt, User.Identity!.Name!, cancellationToken);

    /// <summary>CL → OP or PO by the ordered quantities (MM-BR-553). 422 MM-E-556 when it is not closed.</summary>
    [HttpPost("{id:long}/" + PurchaseRequestRoutes.Reopen), Authorize(Policy = Screen)]
    public Task<PurchaseRequestDto> Reopen(long id, PurchaseRequestActionRequest request, CancellationToken cancellationToken) =>
        service.ReopenAsync(id, request.UpdatedAt, User.Identity!.Name!, cancellationToken);

    // A signed-in user's id; an API key has none, so its request names the requester
    private static long? AppUserId(ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(AuthClaims.Subject), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
}
