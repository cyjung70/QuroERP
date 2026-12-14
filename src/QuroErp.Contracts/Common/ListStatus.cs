namespace QuroErp.Contracts.Common;

/// <summary>
/// The number of rows of one status among the rows of a list's search conditions (screen-templates.md 2 "상태 칩 필터"). The server
/// counts them, so the chips show the counts of the whole result.
/// </summary>
public sealed record StatusCountDto(string Status, int Count);

/// <summary>The XLSX of a list API: the list route with this suffix and the same conditions (screen-templates.md 2 "엑셀").</summary>
public static class ListExport
{
    public const string XlsxSuffix = ".xlsx";

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}
