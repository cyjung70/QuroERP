using QuroErp.Domain.Common.Auth;

namespace QuroErp.Application.Common.Auth;

/// <summary>
/// The edition of the running host (login.md "상위 에디션 확장 지점"). Community registers <see cref="CommunityEditionInfo"/>;
/// a higher-edition host registers its own implementation, which then wins.
/// </summary>
public interface IEditionInfo
{
    /// <summary>One of <see cref="Editions"/>.</summary>
    string Edition { get; }
}

/// <summary>The Community default: always <see cref="Editions.Community"/>.</summary>
public sealed class CommunityEditionInfo : IEditionInfo
{
    public string Edition => Editions.Community;
}

/// <summary>
/// The license state of the running host (login.md "상위 에디션 확장 지점"). Community registers <see cref="NoLicenseStateProvider"/>;
/// a higher-edition host registers the result of its license key check.
/// </summary>
public interface ILicenseStateProvider
{
    /// <summary>One of <see cref="LicenseStates"/>. Read at each sign-in and token refresh, so a change shows from the next one.</summary>
    string LicenseState { get; }
}

/// <summary>The Community default: always <see cref="LicenseStates.None"/>.</summary>
public sealed class NoLicenseStateProvider : ILicenseStateProvider
{
    public string LicenseState => LicenseStates.None;
}

/// <summary>
/// The three usage codes kept on the token, the login response, the login log and the request log (BC-BR-019).
/// </summary>
/// <param name="Edition">One of <see cref="Editions"/>, decided by the server.</param>
/// <param name="LicenseState">One of <see cref="LicenseStates"/>, decided by the server.</param>
/// <param name="ClientType">One of <see cref="ClientTypes"/>, from the request.</param>
public sealed record UsageCodes(string Edition, string LicenseState, string ClientType)
{
    /// <summary>The Community values for a Web client.</summary>
    public static UsageCodes CommunityWeb { get; } = new(Editions.Community, LicenseStates.None, ClientTypes.Web);

    /// <summary>The server's edition and license state now, with the request's client type.</summary>
    public static UsageCodes Of(IEditionInfo edition, ILicenseStateProvider license, string clientType) =>
        new(edition.Edition, license.LicenseState, clientType);
}
