using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuroErp.Api.Common.Auth;
using QuroErp.Application.Common.Home;
using QuroErp.Contracts.Common.Home;

namespace QuroErp.Api.Common.Home;

/// <summary>
/// The home summary (app-shell.md 7.1). Every signed-in user may call it; each value checks the menu of its own screen on the
/// caller's role and is null without it, so the endpoint has no screen policy of its own.
/// </summary>
[ApiController]
public sealed class HomeController(HomeSummaryService service) : ControllerBase
{
    /// <summary>KPI cards and step counts, computed on every request.</summary>
    [HttpGet(HomeRoutes.Summary), Authorize]
    public Task<HomeSummaryDto> Summary(CancellationToken cancellationToken) =>
        service.GetAsync(User.FindFirst(AuthClaims.Role)?.Value, cancellationToken);
}
