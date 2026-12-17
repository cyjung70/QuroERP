using System.Data;

namespace QuroErp.Application.Common.Validation;

/// <summary>Company master ids for the code value rule (validation.md 2, BC-BR-681).</summary>
public interface ICodeExistenceRepository
{
    /// <summary>
    /// The ids of <paramref name="ids"/> that the master of <paramref name="field"/> (see
    /// <see cref="QuroErp.Validation.DocumentRules.CodeFields"/>) has in the company. One query for all ids.
    /// </summary>
    /// <exception cref="ArgumentException">The field names no master.</exception>
    Task<IReadOnlySet<long>> FindExistingIdsAsync(
        string field, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
