using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Application.Common.Auth;

/// <summary>
/// Removes menus from <c>GET /api/auth/me</c> (login.md "상위 에디션 확장 지점", app-shell.md 5, BC-BR-020).
/// Any number may be registered; Community registers none. They run in registration order, after the role and country
/// filtering, on every call, so they see the license state now (<see cref="MenuFilterContext.LicenseState"/> or an injected
/// <see cref="ILicenseStateProvider"/>), not the token's claim.
/// </summary>
public interface IMenuFilter
{
    /// <summary>The menus to keep. A filter can only remove: menus it adds are ignored.</summary>
    ValueTask<IReadOnlyList<AuthMenu>> FilterAsync(
        IReadOnlyList<AuthMenu> menus, MenuFilterContext context, CancellationToken cancellationToken);
}

/// <summary>Who the menus are for, and the server's edition and license state at this call.</summary>
public sealed record MenuFilterContext(long AppUserId, long CompanyId, string? RoleCode, string Edition, string LicenseState);

/// <summary>Applies the registered <see cref="IMenuFilter"/>s to the menus of <c>GET /api/auth/me</c> (app-shell.md 5).</summary>
public static class MenuFilters
{
    /// <summary>
    /// Runs the filters in order. Then a menu group (<c>M</c>) that had program (<c>P</c>) menus under it and lost all of them to
    /// the filters is removed too, and so is everything under a menu the filters removed. With no filters the list is returned as is.
    /// </summary>
    public static async Task<IReadOnlyList<AuthMenu>> ApplyAsync(
        IReadOnlyList<AuthMenu> menus, IReadOnlyList<IMenuFilter> filters, MenuFilterContext context,
        CancellationToken cancellationToken)
    {
        if (filters.Count == 0)
        {
            return menus;
        }

        var kept = menus;
        foreach (var filter in filters)
        {
            var result = await filter.FilterAsync(kept, context, cancellationToken);
            var allowed = result.Select(m => m.MenuCode).ToHashSet(StringComparer.Ordinal);
            kept = kept.Where(m => allowed.Contains(m.MenuCode)).ToList();
        }
        if (kept.Count == menus.Count)
        {
            return menus;
        }

        var parentOf = menus.GroupBy(m => m.MenuCode, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().ParentMenuCode, StringComparer.Ordinal);
        var removed = menus.Select(m => m.MenuCode).ToHashSet(StringComparer.Ordinal);
        removed.ExceptWith(kept.Select(m => m.MenuCode));

        // Groups whose program menus were all removed by the filters
        var programsBefore = ProgramCountByGroup(menus, parentOf);
        var programsAfter = ProgramCountByGroup(kept, parentOf);
        foreach (var (group, count) in programsBefore)
        {
            if (count > 0 && programsAfter.GetValueOrDefault(group) == 0)
            {
                removed.Add(group);
            }
        }

        return kept.Where(m => !removed.Contains(m.MenuCode) && !HasRemovedAncestor(m.MenuCode, parentOf, removed)).ToList();
    }

    // Program menus under each menu of the list, counting every level above them
    private static Dictionary<string, int> ProgramCountByGroup(
        IEnumerable<AuthMenu> menus, IReadOnlyDictionary<string, string?> parentOf)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var menu in menus.Where(m => m.Type == "P"))
        {
            foreach (var ancestor in Ancestors(menu.MenuCode, parentOf))
            {
                counts[ancestor] = counts.GetValueOrDefault(ancestor) + 1;
            }
        }
        return counts;
    }

    private static bool HasRemovedAncestor(string menuCode, IReadOnlyDictionary<string, string?> parentOf, HashSet<string> removed) =>
        Ancestors(menuCode, parentOf).Any(removed.Contains);

    // Parents found in the list, nearest first; stops at a cycle or a parent the list does not have
    private static IEnumerable<string> Ancestors(string menuCode, IReadOnlyDictionary<string, string?> parentOf)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { menuCode };
        var current = menuCode;
        while (parentOf.TryGetValue(current, out var parent) && parent is not null && seen.Add(parent))
        {
            if (!parentOf.ContainsKey(parent))
            {
                yield break;
            }
            yield return parent;
            current = parent;
        }
    }
}
