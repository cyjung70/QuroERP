using System.Collections.Concurrent;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Common.Auth;

namespace QuroErp.Application.Bc.Roles;

/// <summary>What a role may do with a menu (BC-BR-214).</summary>
public enum MenuAccess
{
    None,
    Read,
    Full,
}

/// <summary>
/// Menu permission lookup for the "Screen:&lt;screen path&gt;" API policy (security.md "권한", BC-BR-214). A role's access to a path
/// is the best of its menus with that program id, so two menus on one path add up. Permissions are cached per company and role
/// (menus, roles and assignments are per company, TASK-CORE-093); saving a role's menus clears that role's entry, so the change
/// applies from the next request (BC-BR-215). A Singleton, so the company comes as an argument (the caller's token).
/// The cache lives in this API process: with more than one API instance, a change reaches the other instances only when they restart. [추정]
/// </summary>
public sealed class MenuPermissionService(IRoleRepository roles, IUnitOfWorkFactory unitOfWork)
{
    private const string RequiredCode = "Common-E-005";

    private readonly ConcurrentDictionary<(long CompanyId, string RoleCode), IReadOnlyDictionary<string, bool>> _cache = new();

    public async Task<MenuAccess> GetAccessAsync(long companyId, string roleCode, string screenPath, CancellationToken cancellationToken)
    {
        if (!_cache.TryGetValue((companyId, roleCode), out var paths))
        {
            await using var uow = await unitOfWork.BeginAsync(cancellationToken);
            var permissions = await roles.FindPermissionsAsync(roleCode, companyId, uow.Transaction, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            paths = permissions
                .GroupBy(p => p.ProgramId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Any(p => p.FullAccess), StringComparer.OrdinalIgnoreCase);
            _cache[(companyId, roleCode)] = paths;
        }
        return paths.TryGetValue(screenPath, out var full) ? full ? MenuAccess.Full : MenuAccess.Read : MenuAccess.None;
    }

    /// <summary>
    /// Read and write access of a screen path for the screens' buttons (security.md "화면 쓰기 권한"): the same lookup as the API screen
    /// path policy, so a screen enables a button only when the API would take the change. Roles have no exception, not even admin.
    /// </summary>
    /// <param name="roleCode">The caller's role; none gives no access.</param>
    /// <exception cref="BadRequestException">400 Common-E-005 when no screen path is given.</exception>
    public async Task<ScreenAccessResponse> GetScreenAccessAsync(
        long companyId, string? roleCode, string? screenPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(screenPath))
        {
            throw new BadRequestException(RequiredCode, "path");
        }
        if (string.IsNullOrEmpty(roleCode))
        {
            return new ScreenAccessResponse(false, false);
        }
        var access = await GetAccessAsync(companyId, roleCode, screenPath.Trim(), cancellationToken);
        return new ScreenAccessResponse(access != MenuAccess.None, access == MenuAccess.Full);
    }

    /// <summary>BC-BR-215: call after a role's menus are saved.</summary>
    public void Invalidate(long companyId, string roleCode) => _cache.TryRemove((companyId, roleCode), out _);

    /// <summary>BC-BR-206, BC-BR-215: call after the company's menus change, since every role of the company may hold them.</summary>
    public void InvalidateCompany(long companyId)
    {
        foreach (var key in _cache.Keys.Where(k => k.CompanyId == companyId))
        {
            _cache.TryRemove(key, out _);
        }
    }
}
