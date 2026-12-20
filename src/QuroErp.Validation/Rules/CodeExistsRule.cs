namespace QuroErp.Validation.Rules;

/// <summary>
/// Code values are in the company master (BC-BR-681). All codes of a field are checked with one <see cref="ICodeExistence"/>
/// call, and every cell with a missing code gets an error.
/// </summary>
public static class CodeExistsRule
{
    /// <summary>
    /// Adds <see cref="ValidationCodes.CodeNotFound"/> to each (row, code) whose code the master of <paramref name="field"/>
    /// does not have. Empty codes are skipped (a missing value is the Required rule). Returns true when every code is there.
    /// </summary>
    public static async Task<bool> CheckAsync(ValidationResult result, ICodeExistence codes, string field,
        IEnumerable<(int Row, string? Code)> values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(codes);
        ArgumentNullException.ThrowIfNull(values);
        var cells = values.Where(v => !string.IsNullOrWhiteSpace(v.Code)).Select(v => (v.Row, Code: v.Code!)).ToList();
        if (cells.Count == 0)
        {
            return true;
        }
        var distinct = cells.Select(c => c.Code).Distinct(StringComparer.Ordinal).ToList();
        var missing = await codes.FindMissingAsync(field, distinct, cancellationToken).ConfigureAwait(false);
        var valid = true;
        foreach (var (row, code) in cells.Where(c => missing.Contains(c.Code)))
        {
            result.AddCell(row, field, code, ValidationCodes.CodeNotFound);
            valid = false;
        }
        return valid;
    }

    /// <summary>Checks one cell; prefer the list form when a document has several rows.</summary>
    public static Task<bool> CheckAsync(ValidationResult result, ICodeExistence codes, int row, string field, string? code,
        CancellationToken cancellationToken = default) =>
        CheckAsync(result, codes, field, [(row, code)], cancellationToken);
}
