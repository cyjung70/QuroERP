namespace QuroErp.Validation;

/// <summary>
/// Checks code values against the company masters. The screen calls the find API once with the codes condition; the API
/// asks the repository with the company key (validation.md 2).
/// </summary>
public interface ICodeExistence
{
    /// <summary>
    /// Returns the codes of <paramref name="codes"/> that the master of <paramref name="field"/> (for example itemCode) does
    /// not have. All codes are checked in one call.
    /// </summary>
    Task<IReadOnlySet<string>> FindMissingAsync(string field, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default);
}
