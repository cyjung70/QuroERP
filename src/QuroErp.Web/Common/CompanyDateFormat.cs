using System.Globalization;

namespace QuroErp.Web.Common;

/// <summary>
/// The company date format (dateFormat of GET /api/bc/localization, BC-BR-438) of the user's circuit: date inputs and date columns
/// enter and show dates in it (BC-BR-426). The app shell sets it when it opens and the localization setting screen after a save;
/// until then dates use the user language's pattern (<see cref="DisplayCulture"/>).
/// </summary>
public sealed class CompanyDateFormat
{
    /// <summary>yyyy-MM-dd, MM/dd/yyyy or dd/MM/yyyy; null for the user language's pattern.</summary>
    public string? Format { get; set; }

    /// <summary>The user language's display culture with the company date format.</summary>
    public CultureInfo Culture => DisplayCulture.For(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, Format);

    /// <summary>The culture of the scope's company date format; the user language's when the scope has none (e.g. a test).</summary>
    public static CultureInfo CultureOf(IServiceProvider? services) =>
        services?.GetService<CompanyDateFormat>()?.Culture ?? DisplayCulture.Current;
}
