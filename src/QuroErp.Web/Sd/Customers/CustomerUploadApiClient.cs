using System.Net.Http.Headers;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Sd.Customers;

/// <summary>Customer file API client (api/sd/customers/uploads, SD-UC-048).</summary>
public sealed class CustomerUploadApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The empty UTF-8 CSV file: the header line only (SD-BR-315).</summary>
    public async Task<byte[]> TemplateAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, CustomerRoutes.UploadTemplate), cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>The number of rows and the wrong rows of a file; nothing is saved (SD-BR-316, SD-BR-317).</summary>
    /// <exception cref="ApiProblemException">422 SD-E-315 when the file itself is wrong; 403 without Full Access (SD-BR-318).</exception>
    public async Task<CustomerUploadCheckDto> ValidateAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, Post(CustomerRoutes.UploadValidate, content, fileName), cancellationToken);
        return await response.Content.ReadFromJsonAsync<CustomerUploadCheckDto>(cancellationToken)
            ?? throw new InvalidOperationException("Customer upload API returned an empty check.");
    }

    /// <summary>Checks the file again and saves all its rows in one transaction (SD-BR-317).</summary>
    /// <exception cref="ApiProblemException">
    /// 400 SD-E-317 when any row is wrong (nothing is saved); 422 SD-E-315 when the file itself is wrong; 403 without Full Access.
    /// </exception>
    public async Task<CustomerUploadResultDto> SaveAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, Post(CustomerRoutes.Uploads, content, fileName), cancellationToken);
        return await response.Content.ReadFromJsonAsync<CustomerUploadResultDto>(cancellationToken)
            ?? throw new InvalidOperationException("Customer upload API returned an empty result.");
    }

    private static HttpRequestMessage Post(string uri, byte[] content, string fileName)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new MultipartFormDataContent { { file, CustomerRoutes.UploadFormField, fileName } },
        };
    }
}
