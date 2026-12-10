using System.Data;

namespace QuroErp.Application.Bc.Codes;

/// <summary>A stored Major code without its names.</summary>
/// <param name="MinorCount">Minor codes of the Major, in use or not.</param>
public sealed record CodeMajorRecord(long Id, string MajorCode, bool UseYn, int MinorCount, DateTimeOffset UpdatedAt);

public interface ICodeMajorRepository
{
    /// <summary>
    /// Majors whose code starts with codePrefix (every Major when null), in code order. forUpdate locks the rows, so saves run one at a time
    /// and no Minor code is added to a Major while a save checks it (Minor saves lock their Major row too). Only the company's Majors
    /// (TASK-CORE-093).
    /// </summary>
    Task<IReadOnlyList<CodeMajorRecord>> FindAsync(
        string? codePrefix, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    Task<long> InsertAsync(string majorCode, bool useYn, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <returns>False when the row changed after expectedUpdatedAt.</returns>
    Task<bool> UpdateAsync(
        long id, bool useYn, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sets the given names and removes the null ones. Languages not given keep their names (BC-BR-405). Translations have no company
    /// key: the caller passes a Major of the company it read.
    /// </summary>
    Task SaveNamesAsync(
        long majorId, IReadOnlyDictionary<string, string?> names, string updatedBy, IDbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>Deletes the rows; their translations go with them.</summary>
    Task DeleteAsync(IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
