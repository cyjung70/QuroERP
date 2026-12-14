using System.Net.Http.Headers;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Items;

/// <summary>Item file API client (api/bc/items/uploads, BC-UC-025).</summary>
public sealed class ItemUploadApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>The empty UTF-8 CSV file: the heading line only (MM-BR-826).</summary>
    public async Task<byte[]> TemplateAsync(CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, $"{ItemUploadRoutes.Base}/{ItemUploadRoutes.Template}"), cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    /// <summary>The number of rows and the wrong rows of a file; nothing is saved (MM-BR-827, MM-BR-828).</summary>
    /// <exception cref="ApiProblemException">400 MM-E-826 when the file itself is wrong; 403 without Full Access (MM-BR-829).</exception>
    public async Task<ItemUploadCheckDto> ValidateAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, Post($"{ItemUploadRoutes.Base}/{ItemUploadRoutes.Validate}", content, fileName), cancellationToken);
        return await response.Content.ReadFromJsonAsync<ItemUploadCheckDto>(cancellationToken)
            ?? throw new InvalidOperationException("Item upload API returned an empty check.");
    }

    /// <summary>Checks the file again and registers all its rows in one transaction (MM-BR-828).</summary>
    /// <exception cref="ApiProblemException">
    /// 400 MM-E-828 when any row is wrong (nothing is saved); 400 MM-E-826 when the file itself is wrong; 403 without Full Access.
    /// </exception>
    public async Task<ItemUploadResultDto> SaveAsync(byte[] content, string fileName, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, Post(ItemUploadRoutes.Base, content, fileName), cancellationToken);
        return await response.Content.ReadFromJsonAsync<ItemUploadResultDto>(cancellationToken)
            ?? throw new InvalidOperationException("Item upload API returned an empty result.");
    }

    private static HttpRequestMessage Post(string uri, byte[] content, string fileName)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new MultipartFormDataContent { { file, ItemUploadRoutes.FormField, fileName } },
        };
    }
}
