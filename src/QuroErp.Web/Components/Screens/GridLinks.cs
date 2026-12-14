using Quro.Grid;
using Quro.Grid.Definition;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// A definition grid column drawn as a link to another screen (QuroGrid <c>CellType.Link</c>): the column id and the address,
/// where each <c>{field}</c> is replaced by that field of the row, URL-encoded (QuroGrid 0.5.0-alpha.11). A click or Enter
/// opens the address inside the app, so the screen's unsaved-changes check asks first.
/// </summary>
public sealed record GridLink(string Field, string Href);

/// <summary>
/// The screen definition (.toon) has no link column type yet, so a link column is declared by the screen: the definition column
/// stays a data set field but is not drawn, and the grid component draws a package Link column with the same field, header and
/// width in its place (TASK-CORE-106).
/// </summary>
public static class GridLinks
{
    /// <summary>The definition grid with the shown link columns hidden; the package draws them as declared Link columns.</summary>
    public static GridDef Hide(GridDef grid, IReadOnlyList<GridLink>? links) =>
        links is not { Count: > 0 }
            ? grid
            : grid with { Columns = [.. grid.Columns.Select(c => !c.Hidden && LinkOf(links, c.Id) is not null ? c with { Hidden = true } : c)] };

    /// <summary>The link columns to draw, in definition order, with the definition column that gives their header and width.</summary>
    public static IReadOnlyList<(GridLink Link, ColumnDef Column)> Shown(GridDef? grid, IReadOnlyList<GridLink>? links)
    {
        if (grid is null || links is not { Count: > 0 })
        {
            return [];
        }
        var shown = new List<(GridLink, ColumnDef)>();
        foreach (var column in grid.Columns.Where(c => !c.Hidden))
        {
            if (LinkOf(links, column.Id) is { } link)
            {
                shown.Add((link, column));
            }
        }
        return shown;
    }

    /// <summary>
    /// The grid layout with every column in definition order, the link columns where their definition columns are and the
    /// screen's own columns after them. Null when the layout already has that order.
    /// </summary>
    public static GridLayout? Place(GridLayout layout, GridDef grid, IReadOnlyList<GridLink>? links)
    {
        if (links is not { Count: > 0 })
        {
            return null;
        }
        var byField = layout.Columns.ToDictionary(c => c.Field, StringComparer.OrdinalIgnoreCase);
        var ordered = grid.Columns.Where(c => !c.Hidden).Select(c => byField.GetValueOrDefault(c.Id)).OfType<LayoutColumn>().ToList();
        ordered.AddRange(layout.Columns.Where(c => !ordered.Contains(c)));
        return ordered.SequenceEqual(layout.Columns) ? null : layout with { Columns = ordered };
    }

    private static GridLink? LinkOf(IReadOnlyList<GridLink> links, string field) =>
        links.FirstOrDefault(l => string.Equals(l.Field, field, StringComparison.OrdinalIgnoreCase));
}
