namespace QuroErp.Validation.Dictionary;

/// <summary>
/// A data dictionary domain (data-dictionary.md 1): a varchar with <see cref="Length"/>, or a numeric with
/// <see cref="Precision"/> and <see cref="Scale"/>, the largest number of decimal places that can be stored.
/// </summary>
public sealed record DataDomain(string Name, string Type, int? Length = null, int? Precision = null, int? Scale = null)
{
    public const string Varchar = "varchar";

    public const string Numeric = "numeric";

    public bool IsText => Type == Varchar;

    public bool IsNumeric => Type == Numeric;
}
