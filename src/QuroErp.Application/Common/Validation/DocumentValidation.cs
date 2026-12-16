using QuroErp.Domain.Common;
using QuroErp.Validation;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Application.Common.Validation;

/// <summary>
/// The save API runs the document rule set on the request before it reads anything for the save (validation.md 4): lengths,
/// decimals and the code values of every line, all errors at once.
/// </summary>
public static class DocumentValidation
{
    /// <summary>
    /// Checks the request header (row 0) and its lines (rows 1..n). The values are read by field name (<see cref="FieldValues"/>).
    /// </summary>
    /// <exception cref="FieldErrorsException">400 with every cell error (BC-BR-683).</exception>
    public static async Task EnsureValidAsync<TLine>(
        this ICodeExistence codes, DocumentRuleSet rules, object header, IEnumerable<TLine>? lines, CancellationToken cancellationToken,
        FieldChecks checks = FieldChecks.Format | FieldChecks.Codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        ArgumentNullException.ThrowIfNull(rules);
        var result = await rules.ValidateAsync(
            FieldValues.Of(header), [.. (lines ?? []).Select(l => FieldValues.Of(l))], codes, checks, cancellationToken);
        FieldErrorsException.ThrowIfInvalid(result);
    }
}
