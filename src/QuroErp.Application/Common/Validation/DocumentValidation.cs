using QuroErp.Domain.Common;
using QuroErp.Validation;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Common.Validation;

/// <summary>
/// The save API runs the document rule set on the request before it reads anything for the save (validation.md 4): lengths,
/// decimals, the code values of every line and the fields a request must not carry (BC-BR-545), all errors at once.
/// </summary>
public static class DocumentValidation
{
    /// <summary>
    /// Checks the request header (row 0) and its lines (rows 1..n). The values are read by field name (<see cref="FieldValues"/>).
    /// </summary>
    /// <exception cref="FieldErrorsException">400 with every cell error (BC-BR-683).</exception>
    public static async Task EnsureValidAsync<TLine>(
        this ICodeExistence codes, DocumentRuleSet rules, object header, IEnumerable<TLine>? lines, CancellationToken cancellationToken,
        FieldChecks checks = FieldChecks.Format | FieldChecks.Codes | FieldChecks.Entered)
    {
        ArgumentNullException.ThrowIfNull(codes);
        ArgumentNullException.ThrowIfNull(rules);
        var result = await rules.ValidateAsync(
            FieldValues.Of(header), [.. (lines ?? []).Select(l => FieldValues.Of(l))], codes, checks, cancellationToken);
        FieldErrorsException.ThrowIfInvalid(result);
    }

    /// <summary>
    /// The required fields of the rule set on the header (row 0) and its lines (rows 1..n), for a save that is not a draft: a draft
    /// leaves them to its confirmation (BC-BR-604).
    /// </summary>
    /// <exception cref="FieldErrorsException">400 Validation.Required for every empty required cell (BC-BR-683).</exception>
    public static void EnsureRequired<TLine>(DocumentRuleSet rules, object header, IEnumerable<TLine>? lines)
    {
        ArgumentNullException.ThrowIfNull(rules);
        FieldErrorsException.ThrowIfInvalid(
            rules.Validate(FieldValues.Of(header), [.. (lines ?? []).Select(l => FieldValues.Of(l))], FieldChecks.Required));
    }

    /// <summary>
    /// Refuses the fields the request must not carry, such as the tax amount (BC-BR-545), on the header (row 0) and its lines (rows
    /// 1..n), for a save whose other field rules are not in a shared set yet.
    /// </summary>
    /// <exception cref="FieldErrorsException">400 with every refused cell (BC-BR-683).</exception>
    public static void EnsureNotEntered<TLine>(DocumentRuleSet rules, object header, IEnumerable<TLine>? lines)
    {
        ArgumentNullException.ThrowIfNull(rules);
        FieldErrorsException.ThrowIfInvalid(
            rules.Validate(FieldValues.Of(header), [.. (lines ?? []).Select(l => FieldValues.Of(l))], FieldChecks.Entered));
    }
}
