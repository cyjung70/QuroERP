using System.Data;

namespace QuroErp.Application.Common.Persistence;

/// <summary>
/// Checks the ids a request refers to against the signed-in company (TASK-CORE-088). The service turns the ids that come back
/// into the "not found" error of that reference, so another company's id looks like a missing one (security.md "회사 격리").
/// </summary>
public interface ICompanyReferenceRepository
{
    /// <returns>The given ids with no row of that kind in the company, distinct and in ascending order. Empty when all exist.</returns>
    Task<IReadOnlyList<long>> FindMissingAsync(
        CompanyReference reference, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken);
}
