using System.Collections.Concurrent;
using System.Data;
using QuroErp.Application.Common.Validation;
using QuroErp.Validation.DocumentRules;

namespace QuroErp.Api.Tests.Common.Validation;

/// <summary>Master ids the code value rule finds (BC-BR-681): items 1 to 3 of the test company at start.</summary>
public sealed class InMemoryCodeExistenceRepository : ICodeExistenceRepository
{
    /// <summary>Existing ids by field (see <see cref="CodeFields"/>).</summary>
    public ConcurrentDictionary<string, HashSet<long>> Ids { get; } = new()
    {
        [CodeFields.ItemId] = [1, 2, 3],
    };

    /// <summary>How many lookups ran, by field: the rule asks once per field for all lines.</summary>
    public ConcurrentDictionary<string, int> Calls { get; } = new();

    public Task<IReadOnlySet<long>> FindExistingIdsAsync(
        string field, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        Calls.AddOrUpdate(field, 1, (_, n) => n + 1);
        var known = Ids.GetValueOrDefault(field) ?? [];
        return Task.FromResult<IReadOnlySet<long>>(ids.Where(known.Contains).ToHashSet());
    }
}
