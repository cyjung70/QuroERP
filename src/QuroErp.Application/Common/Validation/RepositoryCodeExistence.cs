using System.Globalization;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Validation;

namespace QuroErp.Application.Common.Validation;

/// <summary>
/// The API side of <see cref="ICodeExistence"/> (validation.md 2): the repository reads the company masters with the company key.
/// It runs before the save transaction, like the code validator, so it uses its own unit of work. A value that is not a whole
/// number is never an id, so it is missing.
/// </summary>
public sealed class RepositoryCodeExistence(ICodeExistenceRepository repository, IUnitOfWorkFactory unitOfWork, ICompanyContext companyContext)
    : ICodeExistence
{
    public async Task<IReadOnlySet<string>> FindMissingAsync(
        string field, IReadOnlyCollection<string> codes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in codes)
        {
            if (long.TryParse(code, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                ids[code] = id;
            }
            else
            {
                missing.Add(code);
            }
        }
        if (ids.Count == 0)
        {
            return missing;
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var existing = await repository.FindExistingIdsAsync(
            field, [.. ids.Values.Distinct()], companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        missing.UnionWith(ids.Where(x => !existing.Contains(x.Value)).Select(x => x.Key));
        return missing;
    }
}
