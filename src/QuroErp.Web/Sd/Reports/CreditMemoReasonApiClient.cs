using System.Globalization;
using QuroErp.Contracts.Sd.Reports;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;
using QuroErp.Web.Mm.PurchaseOrders;

namespace QuroErp.Web.Sd.Reports;

/// <summary>Credit Memo reason report API client (api/sd/reports/credit-memo-reason, SD-UC-010).</summary>
public sealed class CreditMemoReasonApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The customers of the conditions (SD-BR-964).</summary>
    public async Task<IReadOnlyList<CreditMemoReasonRowDto>> SummaryAsync(CreditMemoReasonQuery query, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CreditMemoReasonRoutes.Base, query)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<CreditMemoReasonRowDto>>(cancellationToken) ?? [];
    }

    /// <summary>The same rows as PDF or XLSX (SD-BR-969).</summary>
    public async Task<DownloadedFile> FileAsync(CreditMemoReasonQuery query, bool pdf, CancellationToken cancellationToken)
    {
        var suffix = pdf ? CreditMemoReasonRoutes.PdfSuffix : CreditMemoReasonRoutes.XlsxSuffix;
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, Uri(CreditMemoReasonRoutes.Base + suffix, query)), cancellationToken);
        var name = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        return new DownloadedFile(
            await response.Content.ReadAsByteArrayAsync(cancellationToken), string.IsNullOrEmpty(name) ? "credit-memo-reason" + suffix : name);
    }

    private static string Uri(string route, CreditMemoReasonQuery query)
    {
        var parameters = new List<string>();
        Add(parameters, "fromDt", query.FromDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "toDt", query.ToDt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add(parameters, "cName", query.CName);
        return parameters.Count == 0 ? route : $"{route}?{string.Join('&', parameters)}";
    }

    private static void Add(List<string> parameters, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            parameters.Add($"{name}={System.Uri.EscapeDataString(value.Trim())}");
        }
    }
}
