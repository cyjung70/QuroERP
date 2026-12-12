using System.Globalization;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Contracts.Common;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.CustomerNames;

/// <summary>Customer name change API client (api/bc/change-customer-name, BC-UC-016).</summary>
public sealed class CustomerNameChangeApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>What the change would do: rename or merge, and the document counts (SD-BR-313). Nothing is changed.</summary>
    /// <exception cref="ApiProblemException">422 SD-E-310 or SD-E-314; 403 when the menu is not assigned to the role.</exception>
    public async Task<CustomerNameChangePreviewDto> PreviewAsync(long customerId, string newName, CancellationToken cancellationToken)
    {
        var id = customerId.ToString(CultureInfo.InvariantCulture);
        var uri = $"{CustomerNameChangeRoutes.Base}/{CustomerNameChangeRoutes.Preview}?customerId={id}&newName={Uri.EscapeDataString(newName)}";
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        return await response.Content.ReadFromJsonAsync<CustomerNameChangePreviewDto>(cancellationToken)
            ?? throw new InvalidOperationException("Customer name change API returned an empty body.");
    }

    /// <summary>Renames the customer, or merges it into the customer that has the new name (SD-BR-311, SD-BR-312).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-310 or SD-E-314; 409 Common-E-004 when the change is no longer the confirmed one; 403 Common-E-007 without Full Access.</exception>
    public async Task<CustomerNameChangeResultDto> ChangeAsync(ChangeCustomerNameRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, CustomerNameChangeRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CustomerNameChangeResultDto>(cancellationToken)
            ?? throw new InvalidOperationException("Customer name change API returned an empty body.");
    }
}
