using System.Globalization;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.CreditApplications;

/// <summary>
/// Credit Memo application API client (api/sd/sales-invoices/{id}/credit-applications and api/sd/credit-applications, SD-UC-030,
/// SD-UC-031). The apply path is I from the invoice screen and C from the receipt screen.
/// </summary>
public sealed class CreditApplicationApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>Applied from the invoice screen (SD-UC-030).</summary>
    public const string FromInvoice = "I";

    /// <summary>Applied from the receipt screen (SD-UC-031).</summary>
    public const string FromReceipt = "C";

    /// <summary>The invoice's amounts, the customer's Credit Memos with credit left and this path's lines (SD-BR-259).</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006 when the invoice is gone.</exception>
    public Task<CreditApplicationDto> GetAsync(long salesInvoiceId, CancellationToken cancellationToken) =>
        GetAsync(salesInvoiceId, FromInvoice, cancellationToken);

    /// <param name="applyFlag">I or C.</param>
    /// <exception cref="ApiProblemException">404 Common-E-006 when the invoice is gone.</exception>
    public async Task<CreditApplicationDto> GetAsync(long salesInvoiceId, string applyFlag, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(salesInvoiceId, applyFlag)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">422 SD-E-251, 252, 254, 255, 262, Common-E-005; 409 Common-E-004.</exception>
    public Task<CreditApplicationDto> SaveAsync(long salesInvoiceId, SaveCreditApplicationRequest request, CancellationToken cancellationToken) =>
        SaveAsync(salesInvoiceId, FromInvoice, request, cancellationToken);

    /// <param name="applyFlag">I or C.</param>
    /// <exception cref="ApiProblemException">422 SD-E-251, 252, 254, 255, 262, Common-E-005; 409 Common-E-004.</exception>
    public async Task<CreditApplicationDto> SaveAsync(
        long salesInvoiceId, string applyFlag, SaveCreditApplicationRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, Uri(salesInvoiceId, applyFlag)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>SD-BR-260: the applications of the given invoices by both paths; none for no id.</summary>
    /// <exception cref="ApiProblemException">422 Common-E-005 for more than 200 ids.</exception>
    public async Task<IReadOnlyList<CreditApplicationHistoryDto>> HistoryAsync(
        IReadOnlyCollection<long> salesInvoiceIds, CancellationToken cancellationToken)
    {
        if (salesInvoiceIds.Count == 0)
        {
            return [];
        }
        var ids = string.Join(',', salesInvoiceIds.Select(id => id.ToString(CultureInfo.InvariantCulture)));
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, $"{CreditApplicationRoutes.History}?salesInvoiceIds={ids}"), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CreditApplicationHistoryDto>>(cancellationToken)
            ?? throw new InvalidOperationException("Credit application history API returned an empty body.");
    }

    private static string Uri(long salesInvoiceId, string applyFlag) =>
        $"{CreditApplicationRoutes.Of(salesInvoiceId)}?applyFlag={applyFlag}";

    private static async Task<CreditApplicationDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<CreditApplicationDto>(cancellationToken)
            ?? throw new InvalidOperationException("Credit application API returned an empty body.");
}
