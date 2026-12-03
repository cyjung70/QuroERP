using System.Data;
using QuroErp.Application.Common.Persistence;

namespace QuroErp.Application.Tests.Common;

/// <summary>Every id is the signed-in company's, except the ids a test puts in <see cref="OtherCompany"/>.</summary>
public sealed class FakeCompanyReferences : ICompanyReferenceRepository
{
    public HashSet<(CompanyReference Reference, long Id)> OtherCompany { get; } = [];

    public Task<IReadOnlyList<long>> FindMissingAsync(
        CompanyReference reference, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<long>>([.. ids.Where(id => OtherCompany.Contains((reference, id))).Distinct().Order()]);
}
