using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using QuroErp.Api.Common.Auth;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Sd.CreditApplications;

namespace QuroErp.Api.Sd.CreditApplications;

/// <summary>
/// The screen of a Credit Memo application's path (SD-UC-030, SD-UC-031, BC-BR-214): applyFlag C needs the receipt apply screen,
/// I or none the invoice apply screen; reads need the screen and other methods Full Access on it, as a screen policy (403
/// Common-E-007). It runs before model binding, as a policy does. Any other applyFlag is checked against the invoice apply screen;
/// the action then refuses it (422 Common-E-005).
/// </summary>
public sealed class ApplyPathScreenAttribute()
    : ScreenPathsCheckedAttribute(ScreenPaths.CreditMemoApply, ScreenPaths.CreditMemoApplyReceipt), IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        // The controller's [Authorize] answered 401 or 403 already
        if (context.Result is not null || http.User.Identity?.IsAuthenticated != true)
        {
            return;
        }
        var flag = http.Request.Query["applyFlag"].ToString().Trim();
        var path = string.Equals(flag, CreditApplicationRules.FromReceipt, StringComparison.OrdinalIgnoreCase)
            ? ScreenPaths.CreditMemoApplyReceipt
            : ScreenPaths.CreditMemoApply;
        if (!await http.RequestServices.GetRequiredService<IAuthorizationService>().CanUseAsync(http, path))
        {
            context.Result = new ForbidResult();
        }
    }
}
