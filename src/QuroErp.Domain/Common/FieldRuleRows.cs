using QuroErp.Validation;

namespace QuroErp.Domain.Common;

/// <summary>Line values for a document rule set run, numbered as the document numbers its lines (BC-BR-683: lines from 1).</summary>
public static class FieldRuleRows
{
    /// <summary>
    /// The values of <paramref name="lines"/> as rows <paramref name="before"/> + 1 onwards: the rows before them (saved lines that
    /// were checked when they were saved) have no values and are not checked again.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<string, object?>> After<T>(int before, IEnumerable<T> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var empty = new Dictionary<string, object?>();
        return [.. Enumerable.Repeat<IReadOnlyDictionary<string, object?>>(empty, Math.Max(before, 0)), .. lines.Select(l => FieldValues.Of(l))];
    }
}
