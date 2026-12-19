using QuroErp.Contracts.Bc.Notices;
using QuroErp.Web.Auth;
using QuroErp.Web.Common;

namespace QuroErp.Web.Bc.Notices;

/// <summary>Notice board API client (api/bc/notices, notice-board.md 3). Every signed-in user calls it (BC-BR-651).</summary>
public sealed class NoticeApiClient(HttpClient http, AccessTokenProvider tokens)
{
    /// <summary>One page of notices: pinned first, then the newest (BC-BR-654).</summary>
    public async Task<NoticeListDto> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Get, NoticeRoutes.List(page, pageSize)), cancellationToken);
        return await response.Content.ReadFromJsonAsync<NoticeListDto>(cancellationToken)
            ?? throw new InvalidOperationException("Notice API returned an empty body.");
    }

    /// <summary>The notice with its comments and canEdit.</summary>
    /// <exception cref="ApiProblemException">404 Common-E-006 for a notice of another company or one that is gone.</exception>
    public async Task<NoticeDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(tokens, new HttpRequestMessage(HttpMethod.Get, NoticeRoutes.For(id)), cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">400 with field errors (BC-BR-652).</exception>
    public async Task<NoticeDto> CreateAsync(CreateNoticeRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, NoticeRoutes.Base) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <exception cref="ApiProblemException">400 field errors, 403 BC-E-651 for another user's notice, 409 Common-E-004.</exception>
    public async Task<NoticeDto> UpdateAsync(long id, UpdateNoticeRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, NoticeRoutes.For(id)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await ReadAsync(response, cancellationToken);
    }

    /// <summary>Deletes the notice and its comments (BC-BR-653).</summary>
    /// <exception cref="ApiProblemException">403 BC-E-651 for another user's notice, 409 Common-E-004.</exception>
    public async Task DeleteAsync(long id, int version, CancellationToken cancellationToken)
    {
        using var response = await http.SendAuthorizedAsync(
            tokens, new HttpRequestMessage(HttpMethod.Delete, NoticeRoutes.Delete(id, version)), cancellationToken);
    }

    /// <exception cref="ApiProblemException">400 field errors (BC-BR-655), 404 Common-E-006 when the notice is gone.</exception>
    public async Task<NoticeCommentDto> AddCommentAsync(long noticeId, CreateNoticeCommentRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, NoticeRoutes.CommentsOf(noticeId)) { Content = JsonContent.Create(request) };
        using var response = await http.SendAuthorizedAsync(tokens, message, cancellationToken);
        return await response.Content.ReadFromJsonAsync<NoticeCommentDto>(cancellationToken)
            ?? throw new InvalidOperationException("Notice API returned an empty body.");
    }

    private static async Task<NoticeDto> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        await response.Content.ReadFromJsonAsync<NoticeDto>(cancellationToken)
            ?? throw new InvalidOperationException("Notice API returned an empty body.");
}
