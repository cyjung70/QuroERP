using System.Globalization;
using System.Text;
using System.Text.Json;

namespace QuroErp.Web.Auth;

/// <summary>
/// Reads a claim of the session's own access token, which the Web host got from the API at sign-in and keeps in memory
/// (<see cref="AccessTokenStore"/>). The API checks the signature of every request; the Web host only reads the company to
/// keep its caches apart per company (TASK-CORE-091).
/// </summary>
public static class AccessTokenClaims
{
    /// <summary>The token's company claim (bc_company.id); null when the token has none or cannot be read.</summary>
    public static long? CompanyId(string accessToken)
    {
        var parts = accessToken.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }
        try
        {
            using var payload = JsonDocument.Parse(Base64UrlDecode(parts[1]));
            if (!payload.RootElement.TryGetProperty("company", out var claim))
            {
                return null;
            }
            var text = claim.ValueKind == JsonValueKind.Number ? claim.GetRawText() : claim.GetString();
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    private static byte[] Base64UrlDecode(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
        return Convert.FromBase64String(base64);
    }
}
