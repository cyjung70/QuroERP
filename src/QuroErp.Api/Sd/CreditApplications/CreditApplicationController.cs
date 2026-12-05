using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Sd.CreditApplications;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Sd.CreditApplications;

/// <summary>
/// Credit Memo applications to a sales invoice (SD-UC-030, SD-UC-031). The path picks the screen: I (or none) the invoice apply
/// screen, C the receipt apply screen (ApplyPathScreen). Reading needs that screen and saving needs Full Access on it (BC-BR-214);
/// 403 Common-E-007 otherwise. A save answers 409 Common-E-004 when the invoice's updatedAt is stale.
/// </summary>
[ApiController, Authorize]
public sealed class CreditApplicationController(CreditApplicationService service) : ControllerBase
{
    /// <summary>
    /// The invoice's total, paid, applied and balance, the customer's Credit Memos with credit left and this path's lines
    /// (SD-BR-259), with the customer's available credit (SD-BR-118). 404 Common-E-006; 422 Common-E-005 for an applyFlag other
    /// than I or C.
    /// </summary>
    [HttpGet(CreditApplicationRoutes.Base), ApplyPathScreen]
    public Task<CreditApplicationDto> Get(long id, [FromQuery] string? applyFlag, CancellationToken cancellationToken) =>
        service.GetAsync(id, applyFlag, cancellationToken);

    /// <summary>
    /// 200 with the application after the save; both documents' balances change (SD-BR-253), and the invoice's applied total and
    /// the customer's available credit come back for the receipt screen (SD-BR-260). 422 SD-E-251, 252, 254, 255, 262,
    /// Common-E-005, Common-E-006, BC-E-412; 404 Common-E-006 for the invoice.
    /// </summary>
    [HttpPut(CreditApplicationRoutes.Base), ApplyPathScreen]
    public Task<CreditApplicationDto> Save(
        long id, [FromQuery] string? applyFlag, SaveCreditApplicationRequest request, CancellationToken cancellationToken) =>
        service.SaveAsync(id, applyFlag, request, User.Identity!.Name!, cancellationToken);

    /// <summary>
    /// SD-BR-260: the applications of the receipt lines' invoices by both paths, for the receipt window's history grid; ids are
    /// separated by commas. 422 Common-E-005 for no id, a bad id or more than 200.
    /// </summary>
    [HttpGet(CreditApplicationRoutes.History), Authorize(Policy = ScreenPolicy.Prefix + ScreenPaths.CreditMemoApplyReceipt)]
    public Task<IReadOnlyList<CreditApplicationHistoryDto>> History([FromQuery] string? salesInvoiceIds, CancellationToken cancellationToken) =>
        service.HistoryAsync(salesInvoiceIds, cancellationToken);
}
