using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.CreditApplications;

/// <summary>Credit Memo application API client (api/sd/sales-invoices/{id}/credit-applications, SD-UC-030).</summary>
public sealed class CreditApplicationApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Applied from the invoice screen (SD-UC-030).</summary>
    public const string FromInvoice = "I";

    /// <summary>The invoice's amounts, the customer's Credit Memos with credit left and this path's lines (SD-BR-259).</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006 when the invoice is gone.</exception>
    public async Task<CreditApplicationDto> GetAsync(long salesInvoiceId, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Uri(salesInvoiceId)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 SD-E-251, 252, 254, 255, 262, Common-E-005; 409 Common-E-004.</exception>
    public async Task<CreditApplicationDto> SaveAsync(long salesInvoiceId, SaveCreditApplicationRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, Uri(salesInvoiceId)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    private static string Uri(long salesInvoiceId) => $"{CreditApplicationRoutes.Of(salesInvoiceId)}?applyFlag={FromInvoice}";

    private static async Task<CreditApplicationDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<CreditApplicationDto>(cancellationToken)
            ?? throw new InvalidOperationException("Credit application API returned an empty body.");
}
