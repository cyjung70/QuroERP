namespace QuroErp.Validation.Rules;

/// <summary>
/// A relation between two fields (for example due date not before order date). The error code comes from the business rule
/// that sets the relation (validation.md 2). When either value is missing there is nothing to compare.
/// </summary>
public static class CompareRule
{
    /// <summary>Compares two values that are both there; see the nullable form.</summary>
    public static bool Check<T>(ValidationResult result, int row, string field, T value, CompareOperator op,
        string otherField, T other, string code)
        where T : struct, IComparable<T> =>
        Check(result, row, field, (T?)value, op, otherField, (T?)other, code);

    /// <summary>
    /// Adds <paramref name="code"/> on <paramref name="field"/>, with <paramref name="otherField"/> as {0}, unless
    /// <c><paramref name="value"/> <paramref name="op"/> <paramref name="other"/></c> holds. Returns true when it holds.
    /// </summary>
    public static bool Check<T>(ValidationResult result, int row, string field, T? value, CompareOperator op,
        string otherField, T? other, string code)
        where T : struct, IComparable<T>
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        if (value is not { } left || other is not { } right)
        {
            return true;
        }
        var order = left.CompareTo(right);
        var holds = op switch
        {
            CompareOperator.Equal => order == 0,
            CompareOperator.NotEqual => order != 0,
            CompareOperator.LessThan => order < 0,
            CompareOperator.LessThanOrEqual => order <= 0,
            CompareOperator.GreaterThan => order > 0,
            CompareOperator.GreaterThanOrEqual => order >= 0,
            _ => throw new ArgumentOutOfRangeException(nameof(op), op, null),
        };
        if (!holds)
        {
            result.Add(row, field, code, otherField);
        }
        return holds;
    }
}
