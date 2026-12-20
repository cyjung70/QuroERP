namespace QuroErp.Web.Auth;

/// <summary>
/// The login screen path, start setting <c>Auth:LoginPath</c> (login.md "상위 에디션 확장 지점", BC-BR-020).
/// The cookie authentication, the end of an idle or auto-login session, sign-out and screens that need a sign-in all send here.
/// Community's own screen is <see cref="WebAuthentication.LoginPath"/>, the default. The sign-in API stays <c>/api/auth/*</c>.
/// </summary>
public sealed class WebLoginPath
{
    /// <summary>The start setting key.</summary>
    public const string ConfigurationKey = "Auth:LoginPath";

    public WebLoginPath(string? configured)
    {
        Value = Validate(configured);
    }

    /// <summary>A same-site path starting with <c>/</c>.</summary>
    public string Value { get; }

    /// <summary>Whether the request path is the login screen (case-insensitive, like routing).</summary>
    public bool Is(string? path) => string.Equals(path, Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>The login screen with a return address: <c>?ReturnUrl=</c>.</summary>
    public string WithReturnUrl(string returnUrl) => $"{Value}?ReturnUrl={Uri.EscapeDataString(returnUrl)}";

    /// <summary>The login screen showing a message code above the form, keeping a local return address.</summary>
    public string With(string reason, string? returnUrl = null) =>
        $"{Value}?{WebAuthentication.ReasonQuery}={Uri.EscapeDataString(reason)}"
        + (string.IsNullOrEmpty(returnUrl) ? "" : "&ReturnUrl=" + Uri.EscapeDataString(returnUrl));

    /// <summary>
    /// The setting, or <see cref="WebAuthentication.LoginPath"/> when it is empty. Anything other than a same-site path
    /// (an absolute or protocol-relative address, a backslash, a query or fragment, spaces or control characters) stops the start.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is not a same-site path.</exception>
    public static string Validate(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return WebAuthentication.LoginPath;
        }
        var valid = configured[0] == '/'
            && !configured.StartsWith("//", StringComparison.Ordinal)
            && !configured.Any(c => c is '\\' or '?' or '#' || char.IsWhiteSpace(c) || char.IsControl(c))
            && Uri.IsWellFormedUriString(configured, UriKind.Relative);
        if (!valid)
        {
            throw new InvalidOperationException(
                $"Setting {ConfigurationKey} must be a same-site path starting with '/', such as {WebAuthentication.LoginPath}.");
        }
        return configured;
    }
}
