using QuroErp.Validation.Dictionary;

namespace QuroErp.Validation.Rules;

/// <summary>
/// A number has no more decimal places than the smaller of the domain maximum and the applied places the caller gives
/// (the localization setting: currency decimals, country×module decimals, module setting) (data-dictionary.md 2, BC-BR-681).
/// Trailing zeros do not count: 1.2300 has two places.
/// </summary>
public static class ScaleRule
{
    /// <summary>Checks with the domain of <paramref name="field"/> in <paramref name="dictionary"/>.</summary>
    public static bool Check(ValidationResult result, DataDictionary dictionary, int row, string field, decimal? value,
        int? appliedScale = null, string? appliedScaleCode = null)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        return Check(result, dictionary.GetFieldDomain(field), row, field, value, appliedScale, appliedScaleCode);
    }

    /// <summary>
    /// Adds an error with the allowed places as {0} when the value has more. The code is <see cref="ValidationCodes.Scale"/>;
    /// when the applied places are the smaller limit and <paramref name="appliedScaleCode"/> is given, that code is used
    /// instead (a unit price or a quantity over its applied places keeps BC-E-423, BC-BR-681). Returns true when it fits.
    /// </summary>
    public static bool Check(ValidationResult result, DataDomain domain, int row, string field, decimal? value,
        int? appliedScale = null, string? appliedScaleCode = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(domain);
        if (domain.Scale is not { } domainScale)
        {
            throw new ArgumentException($"Domain {domain.Name} is not a numeric domain.", nameof(domain));
        }
        if (appliedScale < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(appliedScale), appliedScale, "The applied decimal places cannot be negative.");
        }
        var limit = appliedScale is { } applied && applied < domainScale ? applied : domainScale;
        if (value is not { } number || decimal.Round(number, limit) == number)
        {
            return true;
        }
        var code = appliedScaleCode is not null && limit < domainScale ? appliedScaleCode : ValidationCodes.Scale;
        result.AddCell(row, field, number, code, limit);
        return false;
    }
}
