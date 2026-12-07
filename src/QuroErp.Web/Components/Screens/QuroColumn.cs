using System.Globalization;
using Microsoft.AspNetCore.Components;
using QuroErp.Web.Common;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// A grid column. Declared inside a grid's <c>Columns</c>; renders nothing itself, the grid renders the cells.
/// Without <see cref="ChildContent"/> the cell shows <see cref="Value"/>; with it the cell is an editor.
/// </summary>
public sealed class QuroColumn<TRow> : ComponentBase
    where TRow : class
{
    [CascadingParameter]
    public QuroColumnSet<TRow>? Columns { get; set; }

    /// <summary>The screen's field policies, cascaded by the screen type component.</summary>
    [CascadingParameter]
    public QuroFieldPolicy? Policies { get; set; }

    // The company date format of the circuit (BC-BR-438), when the scope has one
    [Inject]
    private IServiceProvider ScopeServices { get; set; } = default!;

    /// <summary>The column's field key (field-policy.md "필드 키"); a HIDDEN column is left out unless "show all fields" is on.</summary>
    [Parameter]
    public string? Policy { get; set; }

    /// <summary>Translated column title.</summary>
    [Parameter, EditorRequired]
    public string Title { get; set; } = "";

    /// <summary>Display and Excel value.</summary>
    [Parameter]
    public Func<TRow, object?>? Value { get; set; }

    /// <summary>Format of an IFormattable value, e.g. N2. Without it a date shows in the company date format (BC-BR-438).</summary>
    [Parameter]
    public string? Format { get; set; }

    /// <summary>A numeric column totalled in the footer row of a read-only list (lookup dialog, sub-grid).</summary>
    [Parameter]
    public bool Sum { get; set; }

    /// <summary>Cell editor, e.g. a QuroText with HideLabel.</summary>
    [Parameter]
    public RenderFragment<TRow>? ChildContent { get; set; }

    protected override void OnInitialized() => Columns?.Add(this);

    internal bool Hidden => Policy is not null && Policies?.Hides(Policy) == true;

    internal string Text(TRow row) => Value?.Invoke(row) switch
    {
        null => "",
        DateOnly date when Format is null => DisplayCulture.FormatDate(date, CompanyDateFormat.CultureOf(ScopeServices)),
        DateTime at when Format is null => DisplayCulture.FormatDate(at, CompanyDateFormat.CultureOf(ScopeServices)),
        DateTimeOffset at when Format is null => DisplayCulture.FormatDate(at.DateTime, CompanyDateFormat.CultureOf(ScopeServices)),
        IFormattable formattable => formattable.ToString(Format, CultureInfo.CurrentCulture),
        var value => value.ToString() ?? "",
    };

    internal RenderFragment Cell(TRow row) => ChildContent?.Invoke(row) ?? (builder => builder.AddContent(0, Text(row)));
}

/// <summary>Columns registered by the <see cref="QuroColumn{TRow}"/> children of a grid.</summary>
public sealed class QuroColumnSet<TRow>
    where TRow : class
{
    private readonly List<QuroColumn<TRow>> _columns = [];

    /// <summary>The columns to draw: those the field policy hides are left out.</summary>
    public IReadOnlyList<QuroColumn<TRow>> Items => [.. _columns.Where(c => !c.Hidden)];

    internal void Add(QuroColumn<TRow> column)
    {
        if (!_columns.Contains(column))
        {
            _columns.Add(column);
        }
    }
}
