using System.Globalization;

namespace QuroErp.Application.Common.Printing;

/// <summary>
/// A column of a list sheet: the resource key of its title, the value of a row and, for a number, its decimals (null shows the value
/// as stored).
/// </summary>
public sealed record ListExcelColumn<TRow>(string TitleKey, Func<TRow, object?> Value, int? Decimals = null);

/// <summary>
/// XLSX of a list API (screen-templates.md 2 "엑셀", <c>GET /api/{module}/{resource}.xlsx?conditions</c>): every row of the search
/// conditions, not only the rows the screen shows. One sheet named by the title key, the column titles in the user's language.
/// </summary>
public interface IListExcel
{
    /// <param name="titleKey">Resource key of the list title, the sheet name.</param>
    /// <param name="columns">The columns in order.</param>
    /// <param name="rows">Every row of the search conditions.</param>
    /// <param name="culture">The user's language of the titles.</param>
    /// <param name="conditions">Search conditions above the rows: a resource key and its value. A condition without a value is left out.</param>
    byte[] Write<TRow>(
        string titleKey, IReadOnlyList<ListExcelColumn<TRow>> columns, IEnumerable<TRow> rows, CultureInfo culture,
        IReadOnlyList<(string LabelKey, object? Value)>? conditions = null);
}
