using System.Net.Http.Headers;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Mm.Vendors;

/// <summary>Vendor file API client (api/mm/vendors/uploads, MM-UC-028).</summary>
public sealed class VendorUploadApiClient(HttpClient http, AccessTokenProvider tokens)
{
    private const string Template = VendorUploadRoutes.Base + "/" + VendorUploadRoutes.Template;
    private const string Validate = VendorUploadRoutes.Base + "/" + VendorUploadRoutes.Validate;

    /// <summary>The empty UTF-8 CSV file: the header line only (MM-BR-860).</summary>
    public async Task<byte[]> TemplateAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, Template), cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>The number of rows and the wrong rows of a file; nothing is saved (MM-BR-861, MM-BR-862).</summary>
    /// <exception cref="ApiProblemException">400 MM-E-860 when the file itself is wrong; 403 without Full Access (MM-BR-863).</exception>
    public async Task<VendorUploadCheckDto> ValidateAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, Post(Validate, content, fileName), cancellationToken);
        return await response.Content.ReadFromJsonAsync<VendorUploadCheckDto>(cancellationToken)
            ?? throw new InvalidOperationException("Vendor upload API returned an empty check.");
    }

    /// <summary>Checks the file again and saves all its rows in one transaction (MM-BR-862).</summary>
    /// <exception cref="ApiProblemException">
    /// 400 MM-E-862 when any row is wrong (nothing is saved); 400 MM-E-860 when the file itself is wrong; 403 without Full Access.
    /// </exception>
    public async Task<VendorUploadResultDto> SaveAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, Post(VendorUploadRoutes.Base, content, fileName), cancellationToken);
        return await response.Content.ReadFromJsonAsync<VendorUploadResultDto>(cancellationToken)
            ?? throw new InvalidOperationException("Vendor upload API returned an empty result.");
    }

    private static HttpRequestMessage Post(string uri, byte[] content, string fileName)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new MultipartFormDataContent { { file, VendorUploadRoutes.FileFormField, fileName } },
        };
    }
}
