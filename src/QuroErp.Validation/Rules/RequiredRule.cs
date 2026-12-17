namespace QuroErp.Validation.Rules;

/// <summary>Required input: null, or a text that is empty or only spaces, is missing (validation.md 1).</summary>
public static class RequiredRule
{
    /// <summary>Adds <see cref="ValidationCodes.Required"/> when the value is missing. Returns true when the value is there.</summary>
    public static bool Check(ValidationResult result, int row, string field, object? value)
    {
        ArgumentNullException.ThrowIfNull(result);
        var present = value switch
        {
            null => false,
            string text => !string.IsNullOrWhiteSpace(text),
            _ => true,
        };
        if (!present)
        {
            result.AddCell(row, field, value, ValidationCodes.Required);
        }
        return present;
    }
}
