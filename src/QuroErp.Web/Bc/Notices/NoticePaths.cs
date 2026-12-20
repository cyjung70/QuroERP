using System.Globalization;

namespace QuroErp.Web.Bc.Notices;

/// <summary>
/// Screen paths of the notice board (notice-board.md 4). They have no side menu and check no menu permission, like my info and the
/// password change: the home's notice area opens them.
/// </summary>
public static class NoticePaths
{
    /// <summary>The list (screen type M, read only).</summary>
    public const string List = "/bc/notice";

    /// <summary>A new notice (screen type S).</summary>
    public const string New = "/bc/notice/new";

    /// <summary>One notice with its comments (screen type S).</summary>
    public static string Of(long id) => string.Create(CultureInfo.InvariantCulture, $"{List}/{id}");
}
