namespace QuroErp.Contracts.Bc.Companies;

/// <summary>
/// Company API routes (BC-UC-007). Base is the signed-in company, so it has no id; List is every company for the company management
/// area (TASK-CORE-101), which has no DELETE and no code change (BC-BR-301, 405).
/// </summary>
public static class CompanyRoutes
{
    public const string Base = "api/bc/company";

    /// <summary>GET lists the companies; POST makes one with its basic data and first admin (BC-BR-301).</summary>
    public const string List = "api/bc/companies";

    /// <summary>GET returns the logo image; PUT uploads it as multipart/form-data field LogoFormField; DELETE removes it.</summary>
    public const string Logo = Base + "/logo";

    public const string LogoFormField = "file";

    /// <summary>Upload limit (PNG or JPEG up to 1 MB). The API checks it again.</summary>
    public const int LogoMaxBytes = 1024 * 1024;
}
