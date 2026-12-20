using System.Globalization;
using QuroErp.Validation.Dictionary;
using QuroErp.Validation.Rules;

namespace QuroErp.Validation.DocumentRules;

/// <summary>Which kinds of field rules a run checks (document-state.md 2: a draft save checks only lengths, decimals and codes).</summary>
[Flags]
public enum FieldChecks
{
    None = 0,

    /// <summary>Required input.</summary>
    Required = 1,

    /// <summary>Text length and decimal places.</summary>
    Format = 2,

    /// <summary>Code values in the company master.</summary>
    Codes = 4,

    All = Required | Format | Codes,

    /// <summary>
    /// Fields a save request must not carry because the server calculates them (BC-BR-545: the tax amount). Only the API runs it on
    /// the request: the Domain and the screen run the set on values that hold the calculated amount, so it is not in <see cref="All"/>.
    /// </summary>
    Entered = 8,
}

/// <summary>
/// The rules of one field: its data dictionary domain (length or decimal places), whether it is required, the master its code
/// value must be in, and the error code of a unit price or quantity with too many decimals.
/// </summary>
/// <param name="Field">Field name (camelCase), as the request, the entity and the screen definition name it.</param>
/// <param name="Domain">The domain of the column the document saves the field in; null when only other rules apply.</param>
/// <param name="CodeField">The field <see cref="ICodeExistence"/> checks the value against (for example itemId); null for none.</param>
/// <param name="ScaleCode">
/// The code of a number with more decimal places than its domain allows, with field and places as args; null uses
/// <see cref="ValidationCodes.Scale"/> with the places as {0}.
/// </param>
/// <param name="NotEnteredCode">
/// The code of a value the request must not carry (<see cref="FieldChecks.Entered"/>); null when the field may be sent.
/// </param>
public sealed record FieldRule(
    string Field, DataDomain? Domain, bool Required = false, string? CodeField = null, string? ScaleCode = null, string? NotEnteredCode = null);

/// <summary>
/// The field rules of one document (validation.md 2 "DocumentRules"): rules of the header (row 0) and of each line (rows 1..n).
/// The screen and the API run the same set; the Domain runs it when it builds the entity. A field the values do not have is not
/// checked, so one set serves the request, the entity and the screen. Every error is returned at once (BC-BR-683).
/// </summary>
public sealed class DocumentRuleSet
{
    /// <summary>A unit price or quantity over its decimal places keeps its own code (BC-BR-681). Args: field, places.</summary>
    public const string AppliedScaleCode = "BC-E-423";

    /// <summary>A tax amount sent in a save request (BC-BR-545). No args.</summary>
    public const string TaxAmountEnteredCode = "BC-E-545";

    /// <summary>The header and line field of the tax amount.</summary>
    public const string TaxAmountField = "taxAmt";

    internal DocumentRuleSet(string name, IReadOnlyList<FieldRule> header, IReadOnlyList<FieldRule> lines)
    {
        Name = name;
        Header = header;
        Lines = lines;
    }

    /// <summary>The document, for messages and tests (for example salesOrder).</summary>
    public string Name { get; }

    public IReadOnlyList<FieldRule> Header { get; }

    public IReadOnlyList<FieldRule> Lines { get; }

    /// <summary>Starts a set whose domains come from <paramref name="dictionary"/> (the embedded one by default).</summary>
    public static DocumentRuleSetBuilder Create(string name, DataDictionary? dictionary = null) =>
        new(name, dictionary ?? DataDictionary.Default);

    /// <summary>The rule of a header field, or null.</summary>
    public FieldRule? HeaderRule(string field) => Header.FirstOrDefault(r => r.Field == field);

    /// <summary>The rule of a line field, or null.</summary>
    public FieldRule? LineRule(string field) => Lines.FirstOrDefault(r => r.Field == field);

    /// <summary>
    /// Runs the length and decimal rules of one field on one value, as the screen does when the user leaves a cell or a field
    /// (validation.md 3). The field name is matched without case, since grid columns and form properties differ in the first letter.
    /// Returns the error on row 0 (header) or row 1 (line), or null when the value fits or the set has no rule for the field.
    /// </summary>
    public ValidationError? CheckField(bool header, string field, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        if ((header ? Header : Lines).FirstOrDefault(r => string.Equals(r.Field, field, StringComparison.OrdinalIgnoreCase)) is not { } rule)
        {
            return null;
        }
        var result = new ValidationResult();
        Check(result, [rule], header ? 0 : 1, new Dictionary<string, object?>(StringComparer.Ordinal) { [rule.Field] = value }, FieldChecks.Format);
        return result.Errors.Count == 0 ? null : result.Errors[0];
    }

    /// <summary>
    /// Runs the required, length and decimal rules on the header (row 0) and the lines (rows 1..n in the order given). Code values
    /// need <see cref="ValidateAsync"/>.
    /// </summary>
    public ValidationResult Validate(
        IReadOnlyDictionary<string, object?> header, IReadOnlyList<IReadOnlyDictionary<string, object?>>? lines = null,
        FieldChecks checks = FieldChecks.Required | FieldChecks.Format)
    {
        ArgumentNullException.ThrowIfNull(header);
        var result = new ValidationResult();
        Check(result, Header, 0, header, checks);
        foreach (var (line, index) in (lines ?? []).Select((l, i) => (l, i)))
        {
            Check(result, Lines, index + 1, line, checks);
        }
        return result;
    }

    /// <summary>
    /// Runs every rule of <paramref name="checks"/>. The codes of one field are checked with one <see cref="ICodeExistence"/>
    /// call for the header and all lines together. Errors are in row order, the header first.
    /// </summary>
    public async Task<ValidationResult> ValidateAsync(
        IReadOnlyDictionary<string, object?> header, IReadOnlyList<IReadOnlyDictionary<string, object?>>? lines, ICodeExistence codes,
        FieldChecks checks = FieldChecks.All, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var rows = new List<IReadOnlyDictionary<string, object?>> { header };
        rows.AddRange(lines ?? []);
        var result = Validate(header, lines, checks & ~FieldChecks.Codes);
        if (checks.HasFlag(FieldChecks.Codes))
        {
            var codeErrors = new ValidationResult();
            var codeRules = Header.Where(r => r.CodeField is not null).Select(r => (Rule: r, Header: true))
                .Concat(Lines.Where(r => r.CodeField is not null).Select(r => (Rule: r, Header: false)));
            foreach (var group in codeRules.GroupBy(x => x.Rule.CodeField!, StringComparer.Ordinal))
            {
                var cells = new List<(int Row, string Field, string Code)>();
                foreach (var (rule, isHeader) in group)
                {
                    foreach (var (values, row) in rows.Select((v, i) => (v, i)).Where(x => (x.i == 0) == isHeader))
                    {
                        if (ValidationResult.TextOf(values.GetValueOrDefault(rule.Field)) is { } code && !string.IsNullOrWhiteSpace(code)
                            && !result.HasError(row, rule.Field))
                        {
                            cells.Add((row, rule.Field, code.Trim()));
                        }
                    }
                }
                if (cells.Count == 0)
                {
                    continue;
                }
                var missing = await codes.FindMissingAsync(
                    group.Key, [.. cells.Select(c => c.Code).Distinct(StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false);
                foreach (var (row, field, code) in cells.Where(c => missing.Contains(c.Code)))
                {
                    codeErrors.AddCell(row, field, code, ValidationCodes.CodeNotFound);
                }
            }
            result.AddRange(codeErrors);
        }
        var ordered = new ValidationResult();
        foreach (var error in result.Errors.OrderBy(e => e.Row))
        {
            ordered.Add(error);
        }
        return ordered;
    }

    private static void Check(ValidationResult result, IReadOnlyList<FieldRule> rules, int row, IReadOnlyDictionary<string, object?> values,
        FieldChecks checks)
    {
        foreach (var rule in rules)
        {
            if (!values.TryGetValue(rule.Field, out var value))
            {
                continue;
            }
            if (rule.NotEnteredCode is { } notEntered && checks.HasFlag(FieldChecks.Entered) && value is not null)
            {
                result.AddCell(row, rule.Field, value, notEntered);
                continue;
            }
            if (rule.Required && checks.HasFlag(FieldChecks.Required) && !RequiredRule.Check(result, row, rule.Field, value))
            {
                continue;
            }
            if (rule.Domain is not { } domain || !checks.HasFlag(FieldChecks.Format))
            {
                continue;
            }
            switch (value)
            {
                case string text when domain.IsText:
                    MaxLengthRule.Check(result, domain, row, rule.Field, text.Trim());
                    break;
                case decimal number when domain.IsNumeric:
                    CheckScale(result, rule, domain, row, number);
                    break;
            }
        }
    }

    private static void CheckScale(ValidationResult result, FieldRule rule, DataDomain domain, int row, decimal number)
    {
        if (rule.ScaleCode is null)
        {
            ScaleRule.Check(result, domain, row, rule.Field, number);
            return;
        }
        var places = domain.Scale!.Value;
        if (decimal.Round(number, places) != number)
        {
            result.AddCell(row, rule.Field, number.ToString(CultureInfo.InvariantCulture), rule.ScaleCode, rule.Field, places);
        }
    }
}
