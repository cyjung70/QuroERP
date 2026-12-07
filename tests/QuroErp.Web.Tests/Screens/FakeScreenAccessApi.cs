using System.Net;
using System.Net.Http.Json;
using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Web.Tests.Screens;

/// <summary>
/// GET api/auth/screen-access by bearer token: the answer of each token is given by the test; a token without one has no menu.
/// Remembers the screen paths it was asked about.
/// </summary>
public sealed class FakeScreenAccessApi : HttpMessageHandler
{
    public Dictionary<string, ScreenAccessResponse> ByToken { get; } = new(StringComparer.Ordinal);

    public List<string> Asked { get; } = [];

    /// <summary>Answers 500 while set, as an API that is down.</summary>
    public bool Fail { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!;
        if (request.Method != HttpMethod.Get || url.AbsolutePath != "/" + AuthRoutes.ScreenAccess)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
        var query = url.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Asked.Add(query["path"]);
        if (Fail)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
        var token = request.Headers.Authorization?.Parameter ?? "";
        var access = ByToken.GetValueOrDefault(token, new ScreenAccessResponse(false, false));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(access) });
    }
}
