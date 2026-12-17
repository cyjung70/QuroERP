using Microsoft.Extensions.Localization;
using Quro.Grid.Data;
using Quro.Grid.Definition;
using QuroErp.Contracts.Common;
using QuroErp.Validation;
using ValidationError = QuroErp.Validation.ValidationError;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// The shared field rules on the screen (validation.md 3, BC-BR-682): a cell or a field is checked when the user leaves it, with the
/// same <see cref="DocumentRuleSet"/> the API runs. Only lengths and decimal places are checked here; code values are read by the
/// grid's lookup rules, which ask the find API with all codes at once (<see cref="GridLookups"/>). Errors are red marks only: the
/// value stays and no message box opens.
/// </summary>
public static class CellRules
{
    /// <summary>
    /// The error of a line (or grid row) field, or null when the value fits. A field the rules do not name is not checked.
    /// </summary>
    public static ValidationError? CheckLine(DocumentRuleSet? rules, string field, object? value) =>
        rules?.CheckField(header: false, field, AsDecimal(value));

    /// <summary>The error of a header field (row 0), or null when the value fits.</summary>
    public static ValidationError? CheckHeader(DocumentRuleSet? rules, string field, object? value) =>
        rules?.CheckField(header: true, field, AsDecimal(value));

    /// <summary>
    /// The text of an error in the user's language. A unit price or quantity over its places (BC-E-423) is shown with the shared
    /// decimals key, as the mark is on the cell itself and needs no field name.
    /// </summary>
    public static string TextOf(ValidationError error, IStringLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(localizer);
        if (error.Code == DocumentRuleSet.AppliedScaleCode && error.Args.Count == 2)
        {
            return localizer[ValidationCodes.Scale, error.Args[1]];
        }
        return error.Args.Count == 0 ? localizer[error.Code] : localizer[error.Code, [.. error.Args]];
    }

    /// <summary>
    /// The mark of an error: its resource key, or its text when the key has placeholders (the grid looks the key up without
    /// arguments, and a text that is not a key is shown as it is).
    /// </summary>
    public static CellMark MarkOf(ValidationError error, IStringLocalizer localizer) =>
        new(CellMarkLevel.Error, error.Args.Count == 0 && error.Code != DocumentRuleSet.AppliedScaleCode ? error.Code : TextOf(error, localizer));

    /// <summary>The 400 cell errors of a problem as rule errors (validation.md 4: the screen moves them to the cells).</summary>
    public static IReadOnlyList<ValidationError> ErrorsOf(ApiProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return [.. (problem.Errors ?? []).Select(e => new ValidationError(e.Row, e.Column, e.Reason, e.Args) { Value = e.Value })];
    }

    /// <summary>The columns a user can change on the grid's rows: editable and shown.</summary>
    public static IReadOnlyList<string> EditableColumns(GridDef grid) =>
        [.. grid.Columns.Where(c => c.Edit != ColumnEdit.ReadOnly && !c.Hidden).Select(c => c.Id)];

    // A number the grid holds as double or int is checked as the decimal the request sends
    private static object? AsDecimal(object? value) => value switch
    {
        double d => (decimal)d,
        float f => (decimal)f,
        int i => (decimal)i,
        long l => (decimal)l,
        _ => value,
    };
}

/// <summary>
/// The rule marks one grid put on its data set (validation.md 3): a cell is checked again when its value changes, the mark goes when
/// it fits, and save checks every editable cell. Marks another part set (a code the lookup did not find, a screen's own mark) are
/// left alone, but counted as errors at save.
/// </summary>
public sealed class GridRuleMarks<TRow>(Func<QuroDataSet<TRow>> data, IStringLocalizer localizer)
    where TRow : class
{
    private readonly HashSet<(int RowKey, string Field)> _marked = [];

    /// <summary>The rule set whose line rules check a row; null checks nothing.</summary>
    public DocumentRuleSet? Rules { get; set; }

    /// <summary>Checks one cell and sets or clears its rule mark. A cell another part marked keeps that mark when the value fits.</summary>
    public void Check(int rowKey, string field)
    {
        var set = data();
        if (!set.RowKeys.Contains(rowKey))
        {
            _marked.Remove((rowKey, field));
            return;
        }
        if (CellRules.CheckLine(Rules, field, set.GetValue(rowKey, field)) is { } error)
        {
            Mark(rowKey, field, error);
        }
        else if (_marked.Remove((rowKey, field)))
        {
            set.SetCellMark(rowKey, field, null!);
        }
    }

    /// <summary>Puts an error on a cell, e.g. one a 400 response named. Editing the cell checks it again.</summary>
    public void Mark(int rowKey, string field, ValidationError error)
    {
        data().SetCellMark(rowKey, field, CellRules.MarkOf(error, localizer));
        _marked.Add((rowKey, field));
    }

    /// <summary>
    /// Checks every column of <paramref name="fields"/> on every row not marked deleted (and not <paramref name="skip"/>), and
    /// returns the cells with an error mark in row order, then column order.
    /// </summary>
    public IReadOnlyList<(int RowKey, string Field)> CheckAll(IReadOnlyList<string> fields, Func<int, string, bool>? skip = null)
    {
        var set = data();
        var errors = new List<(int, string)>();
        foreach (var rowKey in set.RowKeys.Where(k => set.GetState(k) != RowState.Deleted).ToList())
        {
            foreach (var field in fields)
            {
                if (skip?.Invoke(rowKey, field) != true)
                {
                    Check(rowKey, field);
                }
                if (set.GetCellMark(rowKey, field) is { Level: CellMarkLevel.Error })
                {
                    errors.Add((rowKey, field));
                }
            }
        }
        return errors;
    }

    /// <summary>Forgets every rule mark, after the rows are loaded again (the new rows carry no marks).</summary>
    public void Reset() => _marked.Clear();
}
