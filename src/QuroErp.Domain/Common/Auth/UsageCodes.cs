namespace QuroErp.Domain.Common.Auth;

/// <summary>Edition codes (login.md "에디션·클라이언트 구분 코드"). The server decides them; a value sent by a request is ignored (BC-BR-018).</summary>
public static class Editions
{
    public const string Community = "COMMUNITY";
    public const string Enterprise = "ENTERPRISE";
}

/// <summary>License states (login.md "에디션·클라이언트 구분 코드"). The server decides them; a value sent by a request is ignored (BC-BR-018).</summary>
public static class LicenseStates
{
    public const string None = "NONE";
    public const string Valid = "VALID";
    public const string Expired = "EXPIRED";
}

/// <summary>
/// Client types (BC-BR-018). An optional value of the request, for reference only: never used for permissions or billing.
/// </summary>
public static class ClientTypes
{
    public const string Web = "WEB";
    public const string Api = "API";
    public const string Ai = "AI";
    public const string Interface = "INTERFACE";

    private static readonly string[] Known = [Web, Api, Ai, Interface];

    /// <summary>The known client type of <paramref name="value"/> (case-insensitive), or null for an empty or unknown value.</summary>
    public static string? Parse(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : Array.Find(Known, k => string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The client type of a request (BC-BR-018): a known <paramref name="value"/>, otherwise <see cref="Api"/> for an API key caller
    /// and <see cref="Web"/> for everyone else.
    /// </summary>
    public static string Resolve(string? value, bool apiKeyCaller = false) => Parse(value) ?? (apiKeyCaller ? Api : Web);
}
