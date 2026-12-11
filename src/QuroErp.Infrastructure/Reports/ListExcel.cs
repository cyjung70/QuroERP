using System.Globalization;
using QuroErp.Application.Common.Printing;

namespace QuroErp.Infrastructure.Reports;

/// <summary>
/// The list sheet of an M list API on the shared ClosedXML writer (screen-templates.md 2 "엑셀"): titles from resource keys
/// (<see cref="PrintText"/>), the search conditions on top, then every row. Values are written by <see cref="ExcelWriter"/>, so a
/// string is never a formula.
/// </summary>
public sealed class ListExcel(IExcelWriter writer) : IListExcel
{
    public byte[] Write<TRow>(
        string titleKey, IReadOnlyList<ListExcelColumn<TRow>> columns, IEnumerable<TRow> rows, CultureInfo culture,
        IReadOnlyList<(string LabelKey, object? Value)>? conditions = null)
    {
        string T(string key) => PrintText.Get(key, culture);
        var fields = (conditions ?? [])
            .Where(c => c.Value is not null && c.Value is not string { Length: 0 })
            .Select(c => new ExcelField(T(c.LabelKey), c.Value))
            .ToList();
        var lines = rows.Select(r => (IReadOnlyList<object?>)[.. columns.Select(c => c.Value(r))]).ToList();
        return writer.Write(new ExcelSheet(T(titleKey), fields, [.. columns.Select(c => new ExcelColumn(T(c.TitleKey), c.Decimals))], lines));
    }
}
