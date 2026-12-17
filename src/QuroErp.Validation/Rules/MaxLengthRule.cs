using QuroErp.Validation.Dictionary;

namespace QuroErp.Validation.Rules;

/// <summary>
/// A text is not longer than the length of its domain (BC-BR-681). The length counts characters, as a PostgreSQL varchar does.
/// </summary>
public static class MaxLengthRule
{
    /// <summary>Checks with the domain of <paramref name="field"/> in <paramref name="dictionary"/>.</summary>
    public static bool Check(ValidationResult result, DataDictionary dictionary, int row, string field, string? value)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return Check(result, dictionary.GetFieldDomain(field), row, field, value);
    }

    /// <summary>Adds <see cref="ValidationCodes.MaxLength"/> ({0} the length) when the text is longer. Returns true when it fits.</summary>
    public static bool Check(ValidationResult result, DataDomain domain, int row, string field, string? value)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(domain);
        if (domain.Length is not { } length)
        {
            throw new ArgumentException($"Domain {domain.Name} is not a text domain.", nameof(domain));
        }
        if (value is null || value.EnumerateRunes().Count() <= length)
        {
            return true;
        }
        result.AddCell(row, field, value, ValidationCodes.MaxLength, length);
        return false;
    }
}
