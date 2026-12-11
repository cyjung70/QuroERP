using QuroErp.Contracts.Common.Home;
using QuroErp.Web.Auth;

namespace QuroErp.Web.Common;

/// <summary>Home summary API client (GET api/home/summary, app-shell.md 7.1).</summary>
public sealed class HomeSummaryApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The KPI cards and step counts, computed by the API on every call.</summary>
    public async Task<HomeSummaryDto> GetAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, HomeRoutes.Summary), cancellationToken);
        return await response.Content.ReadFromJsonAsync<HomeSummaryDto>(cancellationToken)
            ?? throw new InvalidOperationException("Home summary API returned an empty body.");
    }
}
