using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Localization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using QuroErp.Contracts.Common;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Mm.Vendors;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Domain.Common.Auth;

namespace QuroErp.Api.Mcp;

/// <summary>
/// A partner in <c>partner_search</c>: code, name, role (CUSTOMER or VENDOR), phone, e-mail and valid flag. Customers and vendors
/// have no separate code: the unique name is the code (SD-BR-302, MM-BR-852), so code and name carry the same value.
/// </summary>
public sealed record McpPartnerSummary(string PartnerCode, string PartnerName, string Role, string? Phone, string? Email, string? ValidFlag);

/// <summary>The billing address of a partner.</summary>
public sealed record McpPartnerAddress(string? Addr1, string? Addr2, string? City, string? State, string? Country, string? ZipCode);

/// <summary>A partner in <c>partner_get</c>: the summary fields plus address, contacts, currency and payment terms.</summary>
public sealed record McpPartnerDetail(
    string PartnerCode,
    string PartnerName,
    string Role,
    string? Phone,
    string? Email,
    string? ValidFlag,
    McpPartnerAddress Address,
    string? Contact,
    string? Contact2,
    string? CurrencyCode,
    string? Terms);

/// <summary>
/// Result of <c>partner_search</c>: the list result (mcp-server.md 3장 "결과 형식") plus the roles the caller may not read
/// (BC-BR-693), e.g. <c>["VENDOR"]</c> for a caller with the customer screen only. Empty when every asked role was read.
/// </summary>
public sealed record McpPartnerListResult(IReadOnlyList<McpPartnerSummary> Items, bool Truncated, int? Total, IReadOnlyList<string> DeniedRoles);

/// <summary>
/// Partner tools (mcp-server.md 3장): thin adapters over <c>GET /api/sd/customers</c> and <c>GET /api/mm/vendors</c>. Those reads
/// are open to every signed-in caller, so each role is first checked with <c>GET /api/auth/screen-access</c> against the customer
/// or vendor screen, the same menu permission the screen path policy uses (BC-BR-693). Company isolation stays with the REST API.
/// </summary>
[McpServerToolType]
public static class PartnerTools
{
    public const string SearchTool = "partner_search";
    public const string GetTool = "partner_get";

    public const string Customer = "CUSTOMER";
    public const string Vendor = "VENDOR";

    /// <summary>A role value that is neither CUSTOMER nor VENDOR. Args: argument name, value.</summary>
    public const string InvalidRoleCode = "Common-E-002";

    private static readonly string[] AllRoles = [Customer, Vendor];

    [McpServerTool(Name = SearchTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Searches customers and vendors by part of the name (the name is the partner code). Returns code, name, role, "
        + "phone, e-mail and valid flag. deniedRoles lists the roles the caller has no screen permission for.")]
    public static async Task<CallToolResult> SearchAsync(
        IQuroRestClient rest,
        McpRowLimit rowLimit,
        IStringLocalizer<ApiResource> localizer,
        [Description("Part of the partner code or name. Empty: all partners.")] string? query = null,
        [Description("CUSTOMER or VENDOR. Empty: both.")] string? role = null,
        [Description("Most rows to return over both roles together. Default 50, at most 200.")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        string[] roles;
        if (string.IsNullOrWhiteSpace(role))
        {
            roles = AllRoles;
        }
        else if (Normalize(role) is { } one)
        {
            roles = [one];
        }
        else
        {
            return McpToolResults.Error(InvalidRole(localizer, role));
        }

        var take = rowLimit.Resolve(limit);
        var denied = new List<string>();
        var rows = new List<McpPartnerSummary>();
        var total = 0;
        foreach (var r in roles)
        {
            var access = await CanReadAsync(rest, r, cancellationToken);
            if (access.Error is { } accessError)
            {
                return McpToolResults.Error(accessError);
            }
            if (!access.Value)
            {
                denied.Add(r);
                continue;
            }

            var (summaries, count, error) = await SearchRoleAsync(rest, r, query, take, cancellationToken);
            if (error is { Code: ProblemCodes.Forbidden })
            {
                denied.Add(r);
                continue;
            }
            if (error is not null)
            {
                return McpToolResults.Error(error);
            }
            rows.AddRange(summaries);
            total += count;
        }
        if (denied.Count == roles.Length)
        {
            // No asked role may be read: a tool error without any data (BC-BR-693)
            return McpToolResults.Error(Forbidden(localizer));
        }

        // Both roles: merged in name order, then the one row cap over the two (BC-BR-695)
        var merged = rows
            .OrderBy(p => p.PartnerName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Role, StringComparer.Ordinal);
        var list = rowLimit.Take(merged, limit, total);
        return McpToolResults.Ok(new McpPartnerListResult(list.Items, list.Truncated, list.Total, denied));
    }

    [McpServerTool(Name = GetTool, ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Reads one customer or vendor by partner code (its name): code, name, role, phone, e-mail, valid flag, address, "
        + "contacts, currency and payment terms. item is null when there is no such partner.")]
    public static async Task<CallToolResult> GetAsync(
        IQuroRestClient rest,
        IStringLocalizer<ApiResource> localizer,
        [Description("CUSTOMER or VENDOR.")] string role,
        [Description("Partner code, which is the customer or vendor name (exact).")] string partnerCode,
        CancellationToken cancellationToken = default)
    {
        if (Normalize(role) is not { } partnerRole)
        {
            return McpToolResults.Error(InvalidRole(localizer, role));
        }

        var access = await CanReadAsync(rest, partnerRole, cancellationToken);
        if (access.Error is { } accessError)
        {
            return McpToolResults.Error(accessError);
        }
        if (!access.Value)
        {
            return McpToolResults.Error(Forbidden(localizer));
        }

        // Names are stored trimmed in upper case (SD-BR-302, MM-BR-852)
        var code = partnerCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
        {
            return McpToolResults.Ok(new McpItemResult<McpPartnerDetail>(null));
        }

        // Code → id through the list API (name contains), then the one-record API (mcp-server.md 3장)
        var found = await FindIdAsync(rest, partnerRole, code, cancellationToken);
        if (found.Error is { } findError)
        {
            return McpToolResults.Error(findError);
        }
        if (found.Value is not { } id)
        {
            return McpToolResults.Ok(new McpItemResult<McpPartnerDetail>(null));
        }

        var path = $"/{BasePath(partnerRole)}/{id.ToString(CultureInfo.InvariantCulture)}";
        McpPartnerDetail? detail;
        McpToolError? error;
        if (partnerRole == Customer)
        {
            var customer = await rest.GetAsync<CustomerDto>(path, cancellationToken);
            (detail, error) = (customer.Value is { } c ? ToDetail(c) : null, customer.Error);
        }
        else
        {
            var vendor = await rest.GetAsync<VendorDto>(path, cancellationToken);
            (detail, error) = (vendor.Value is { } v ? ToDetail(v) : null, vendor.Error);
        }
        // 404 (gone, or another company's id): "not found", never an error (BC-BR-693)
        return error is not null ? McpToolResults.Error(error) : McpToolResults.Ok(new McpItemResult<McpPartnerDetail>(detail));
    }

    /// <summary>CUSTOMER or VENDOR in upper case, null for any other value.</summary>
    private static string? Normalize(string? role)
    {
        var value = role?.Trim().ToUpperInvariant();
        return value is Customer or Vendor ? value : null;
    }

    private static string BasePath(string role) => role == Customer ? CustomerRoutes.Base : VendorRoutes.Base;

    private static string ScreenPath(string role) => role == Customer ? ScreenPaths.Customer : ScreenPaths.Vendor;

    /// <summary>Read access of the role's screen, decided by the REST API like the screen path policy (BC-BR-214).</summary>
    private static async Task<(bool Value, McpToolError? Error)> CanReadAsync(IQuroRestClient rest, string role, CancellationToken cancellationToken)
    {
        var result = await rest.GetAsync<ScreenAccessResponse>("/" + AuthRoutes.ScreenAccessOf(ScreenPath(role)), cancellationToken);
        if (result.Error is { } error)
        {
            return (false, error);
        }
        return (result.Value?.CanRead == true, null);
    }

    private static async Task<(IReadOnlyList<McpPartnerSummary> Rows, int Total, McpToolError? Error)> SearchRoleAsync(
        IQuroRestClient rest, string role, string? query, int take, CancellationToken cancellationToken)
    {
        var path = ListPath(role, query, page: 1, take);
        if (role == Customer)
        {
            var customers = await rest.GetAsync<CustomerListDto>(path, cancellationToken);
            var items = customers.Value?.Items ?? [];
            return (items.Select(ToSummary).ToList(), customers.Value?.Total ?? items.Count, customers.Error);
        }
        var vendors = await rest.GetAsync<VendorListDto>(path, cancellationToken);
        var rows = vendors.Value?.Items ?? [];
        return (rows.Select(ToSummary).ToList(), vendors.Value?.Total ?? rows.Count, vendors.Error);
    }

    /// <summary>The id of the partner whose name is exactly <paramref name="code"/>, paging through the name-contains matches.</summary>
    internal static async Task<(long? Value, McpToolError? Error)> FindIdAsync(
        IQuroRestClient rest, string role, string code, CancellationToken cancellationToken)
    {
        // Both list APIs share the page size limit (api.md "기타")
        const int size = CustomerRoutes.MaxPageSize;
        for (var page = 1; ; page++)
        {
            var path = ListPath(role, code, page, size);
            IReadOnlyList<(long Id, string Name)> rows;
            int total;
            if (role == Customer)
            {
                var customers = await rest.GetAsync<CustomerListDto>(path, cancellationToken);
                if (customers.Error is { } error)
                {
                    return (null, error);
                }
                rows = [.. (customers.Value?.Items ?? []).Select(c => (c.Id, c.CName))];
                total = customers.Value?.Total ?? 0;
            }
            else
            {
                var vendors = await rest.GetAsync<VendorListDto>(path, cancellationToken);
                if (vendors.Error is { } error)
                {
                    return (null, error);
                }
                rows = [.. (vendors.Value?.Items ?? []).Select(v => (v.Id, v.VName))];
                total = vendors.Value?.Total ?? 0;
            }
            foreach (var (id, name) in rows)
            {
                if (string.Equals(name, code, StringComparison.OrdinalIgnoreCase))
                {
                    return (id, null);
                }
            }
            if (rows.Count < size || page * size >= total)
            {
                return (null, null);
            }
        }
    }

    private static string ListPath(string role, string? name, int page, int size)
    {
        var nameParameter = role == Customer ? "cName" : "vName";
        var path = $"/{BasePath(role)}?page={page.ToString(CultureInfo.InvariantCulture)}&size={size.ToString(CultureInfo.InvariantCulture)}";
        return string.IsNullOrWhiteSpace(name) ? path : $"{path}&{nameParameter}={Uri.EscapeDataString(name.Trim())}";
    }

    private static McpPartnerSummary ToSummary(CustomerDto c) => new(c.CName, c.CName, Customer, c.Phone1, c.Email, c.ValidFlag);

    private static McpPartnerSummary ToSummary(VendorDto v) => new(v.VName, v.VName, Vendor, v.Phone1, v.Email, v.ValidFlag);

    private static McpPartnerDetail ToDetail(CustomerDto c) => new(
        c.CName, c.CName, Customer, c.Phone1, c.Email, c.ValidFlag,
        new McpPartnerAddress(c.Addr1, c.Addr2, c.City, c.State, c.Country, c.ZipCode),
        c.Contact, c.Contact2, c.CurrencyCode, c.Terms);

    private static McpPartnerDetail ToDetail(VendorDto v) => new(
        v.VName, v.VName, Vendor, v.Phone1, v.Email, v.ValidFlag,
        new McpPartnerAddress(v.Addr1, v.Addr2, v.City, v.State, v.Country, v.ZipCode),
        v.Contact, v.Contact2, v.CurrencyCode, v.Terms);

    private static McpToolError Forbidden(IStringLocalizer localizer) => new(ProblemCodes.Forbidden, localizer[ProblemCodes.Forbidden].Value);

    private static McpToolError InvalidRole(IStringLocalizer localizer, string? value) =>
        new(InvalidRoleCode, localizer[InvalidRoleCode, "role", value ?? ""].Value);
}
