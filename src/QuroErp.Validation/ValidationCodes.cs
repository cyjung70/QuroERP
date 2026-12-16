namespace QuroErp.Validation;

/// <summary>
/// The shared resource keys of the field rules (validation.md 2). Rules between fields use the error code of their business rule.
/// </summary>
public static class ValidationCodes
{
    public const string Required = "Validation.Required";

    /// <summary>{0}: the maximum length.</summary>
    public const string MaxLength = "Validation.MaxLength";

    /// <summary>{0}: the maximum number of decimal places.</summary>
    public const string Scale = "Validation.Scale";

    public const string CodeNotFound = "Validation.CodeNotFound";
}
