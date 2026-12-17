namespace QuroErp.Validation;

/// <summary>
/// One cell error (BC-BR-683): <paramref name="Row"/> is the line number (0 for the header, lines from 1),
/// <paramref name="Field"/> the field name (glossary camelCase, the screen definition field id), <paramref name="Code"/>
/// the resource key or error code, and <paramref name="Args"/> the values for the placeholders of that text.
/// </summary>
public sealed record ValidationError(int Row, string Field, string Code, IReadOnlyList<object> Args)
{
    public ValidationError(int row, string field, string code)
        : this(row, field, code, [])
    {
    }

    /// <summary>
    /// The value the cell has, as text (numbers in invariant culture); null when it is empty. The 400 response returns it as
    /// <c>value</c> (BC-BR-683). It is not part of equality: the same rule on the same cell is the same error.
    /// </summary>
    public string? Value { get; init; }

    public bool Equals(ValidationError? other) =>
        other is not null && Row == other.Row && Field == other.Field && Code == other.Code && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => HashCode.Combine(Row, Field, Code, Args.Count);
}
