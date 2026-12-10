using System.Data;
using QuroErp.Application.Bc.Items;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Application.Tests.Bc.Items;

/// <summary>Groups and items in memory; Saves records each write.</summary>
public sealed class FakeAlternateItemRepository : IAlternateItemRepository
{
    public Dictionary<long, AlternateItemGroupRecord> Groups { get; } = [];

    /// <summary>Items by code; the group is the stored one.</summary>
    public Dictionary<string, AlternateItemCandidate> Items { get; } = [];

    public List<(long GroupId, IReadOnlyCollection<long> JoinIds, IReadOnlyCollection<long> LeaveIds, string UpdatedBy)> Saves { get; } = [];

    public List<bool> GroupLocks { get; } = [];

    /// <summary>The company of every call (TASK-CORE-095).</summary>
    public List<long> CompanyIds { get; } = [];

    public Task<AlternateItemGroupRecord?> FindGroupByCodeAsync(string groupCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        Track(companyId, Groups.Values.FirstOrDefault(g => g.AltItemGroupCd == groupCode));

    public Task<AlternateItemGroupRecord?> FindGroupAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        GroupLocks.Add(forUpdate);
        return Task.FromResult(Groups.GetValueOrDefault(id));
    }

    public Task<IReadOnlyList<AlternateItemMemberRecord>> FindMembersAsync(long groupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        IReadOnlyList<AlternateItemMemberRecord> rows = Items.Values
            .Where(i => i.GroupId == groupId)
            .OrderBy(i => i.ItemCd, StringComparer.Ordinal)
            .Select(i => new AlternateItemMemberRecord(i.Id, i.ItemCd, "Name " + i.ItemCd))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<AlternateItemCandidate>> FindCandidatesAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        IReadOnlyList<AlternateItemCandidate> rows = itemCds.Where(Items.ContainsKey).Select(c => Items[c]).ToList();
        return Task.FromResult(rows);
    }

    public Task SaveAsync(
        long groupId, IReadOnlyCollection<long> joinIds, IReadOnlyCollection<long> leaveIds, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        CompanyIds.Add(companyId);
        Saves.Add((groupId, joinIds, leaveIds, updatedBy));
        var group = Groups[groupId];
        foreach (var item in Items.Values.ToList())
        {
            if (joinIds.Contains(item.Id))
            {
                Items[item.ItemCd] = item with { GroupId = groupId, GroupCd = group.AltItemGroupCd };
            }
            else if (leaveIds.Contains(item.Id))
            {
                Items[item.ItemCd] = item with { GroupId = null, GroupCd = null };
            }
        }
        Groups[groupId] = group with { UpdatedAt = group.UpdatedAt.AddSeconds(1) };
        return Task.CompletedTask;
    }

    private Task<T> Track<T>(long companyId, T value)
    {
        CompanyIds.Add(companyId);
        return Task.FromResult(value);
    }
}
