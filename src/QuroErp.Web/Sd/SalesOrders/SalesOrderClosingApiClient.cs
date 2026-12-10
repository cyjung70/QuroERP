using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.SalesOrders;

/// <summary>Sales order closing API client (api/sd/sales-order-closing, SD-UC-005).</summary>
public sealed class SalesOrderClosingApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Every closing of the company, latest close date first.</summary>
    public async Task<IReadOnlyList<SalesOrderClosingDto>> ListAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, SalesOrderClosingRoutes.Base), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<SalesOrderClosingDto>>(cancellationToken) ?? [];
    }

    /// <summary>Closes the orders dated in the period (SD-BR-013).</summary>
    /// <exception cref="ApiProblemException">422 Common-E-005 without a closing date, SD-E-013 for a wrong period.</exception>
    public async Task<CloseSalesOrdersResult> CloseAsync(CloseSalesOrdersRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{SalesOrderClosingRoutes.Base}/{SalesOrderClosingRoutes.Close}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CloseSalesOrdersResult>(cancellationToken)
            ?? throw new InvalidOperationException("Sales order closing API returned an empty body.");
    }

    /// <summary>Cancels the last closing (SD-BR-014).</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006; 409 SD-E-014 when it is not the last closing.</exception>
    public async Task<CancelSalesOrderClosingResult> CancelAsync(CancelSalesOrderClosingRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{SalesOrderClosingRoutes.Base}/{SalesOrderClosingRoutes.Cancel}")
        {
            Content = JsonContent.Create(request),
        };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CancelSalesOrderClosingResult>(cancellationToken)
            ?? throw new InvalidOperationException("Sales order closing API returned an empty body.");
    }
}
