using System.Globalization;

namespace QuroErp.Validation;

/// <summary>
/// Every cell error of one validation run. Rules add to it and never stop at the first error (BC-BR-683).
/// </summary>
public sealed class ValidationResult
{
    private readonly List<ValidationError> _errors = [];

    public IReadOnlyList<ValidationError> Errors => _errors;

    public bool IsValid => _errors.Count == 0;

    public void Add(ValidationError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _errors.Add(error);
    }

    public void Add(int row, string field, string code, params object[] args) =>
        Add(new ValidationError(row, field, code, args));

    /// <summary>Adds an error with the value the cell has (see <see cref="ValidationError.Value"/>).</summary>
    public void AddCell(int row, string field, object? value, string code, params object[] args) =>
        Add(new ValidationError(row, field, code, args) { Value = TextOf(value) });

    public void AddRange(ValidationResult other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _errors.AddRange(other._errors);
    }

    /// <summary>True when the cell has at least one error.</summary>
    public bool HasError(int row, string field) => _errors.Exists(e => e.Row == row && e.Field == field);

    /// <summary>A cell value as the text the response shows: numbers and dates in invariant culture, null stays null.</summary>
    public static string? TextOf(object? value) => value switch
    {
        null => null,
        string text => text,
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
