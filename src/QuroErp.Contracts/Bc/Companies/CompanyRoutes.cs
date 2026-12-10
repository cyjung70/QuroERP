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

    /// <summary>POST deactivates the company with the code in the path; only a system admin (BC-BR-322, BC-BR-323).</summary>
    public const string Deactivate = List + "/{companyCode}/deactivate";

    /// <summary>POST activates the company with the code in the path again; only a system admin (BC-BR-322, BC-BR-323).</summary>
    public const string Activate = List + "/{companyCode}/activate";

    public static string DeactivatePath(string companyCode) => $"{List}/{Uri.EscapeDataString(companyCode)}/deactivate";

    public static string ActivatePath(string companyCode) => $"{List}/{Uri.EscapeDataString(companyCode)}/activate";

    /// <summary>GET returns the logo image; PUT uploads it as multipart/form-data field LogoFormField; DELETE removes it.</summary>
    public const string Logo = Base + "/logo";

    public const string LogoFormField = "file";

    /// <summary>Upload limit (PNG or JPEG up to 1 MB). The API checks it again.</summary>
    public const int LogoMaxBytes = 1024 * 1024;
}
