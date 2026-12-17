using QuroErp.Validation;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Domain.Common;

/// <summary>
/// Field rules failed (validation.md 4, BC-BR-683): the API returns 400 with every cell error in the ProblemDetails extension
/// "errors". Code and Args are those of the first error, so a caller that handles a <see cref="DomainException"/> still sees a
/// code with its message args.
/// </summary>
public sealed class FieldErrorsException : DomainException
{
    public FieldErrorsException(ValidationResult result)
        : this(First(result), result)
    {
    }

    private FieldErrorsException(ValidationError first, ValidationResult result)
        : base(first.Code, [.. first.Args])
    {
        Errors = result.Errors;
    }

    /// <summary>Every cell error, in row order (the header first).</summary>
    public IReadOnlyList<ValidationError> Errors { get; }

    /// <summary>Throws when the result has an error.</summary>
    /// <exception cref="FieldErrorsException">With every error of <paramref name="result"/>.</exception>
    public static void ThrowIfInvalid(ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.IsValid)
        {
            throw new FieldErrorsException(result);
        }
    }

    /// <summary>
    /// Runs the length and decimal rules of <paramref name="rules"/> on the header and line values (validation.md 2: the Domain
    /// runs the set when it builds the entity) and throws when any fails.
    /// </summary>
    /// <exception cref="FieldErrorsException">With every cell error.</exception>
    public static void Check(DocumentRuleSet rules, IReadOnlyDictionary<string, object?> header,
        IReadOnlyList<IReadOnlyDictionary<string, object?>>? lines = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ThrowIfInvalid(rules.Validate(header, lines, FieldChecks.Format));
    }

    private static ValidationError First(ValidationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.IsValid ? throw new ArgumentException("The result has no error.", nameof(result)) : result.Errors[0];
    }
}
