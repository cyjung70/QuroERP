using Microsoft.Extensions.Options;

namespace QuroErp.Api.Mcp;

/// <summary>Result of a list tool: <c>{ items, truncated, total? }</c> (mcp-server.md 3장 "결과 형식").</summary>
public sealed record McpListResult<T>(IReadOnlyList<T> Items, bool Truncated, int? Total = null);

/// <summary>Result of a one-record tool: <c>{ item }</c>, null when not found (mcp-server.md 3장 "결과 형식").</summary>
public sealed record McpItemResult<T>(T? Item);

/// <summary>Row cap of every list tool (BC-BR-695): <c>limit</c> default 50, at most 200, both from settings.</summary>
public sealed class McpRowLimit(IOptions<McpOptions> options)
{
    /// <summary>The rows to return for <paramref name="limit"/>: the default when missing or below 1, the maximum when above it.</summary>
    public int Resolve(int? limit)
    {
        var max = Math.Max(1, options.Value.MaxLimit);
        var requested = limit is > 0 ? limit.Value : options.Value.DefaultLimit;
        return Math.Clamp(requested, 1, max);
    }

    /// <summary>The first <see cref="Resolve"/> rows of <paramref name="rows"/>; <c>truncated</c> when more were left out.</summary>
    public McpListResult<T> Take<T>(IEnumerable<T> rows, int? limit, int? total = null)
    {
        var take = Resolve(limit);
        // One row more than the cap tells whether rows were cut without reading them all
        var items = rows.Take(take + 1).ToList();
        var truncated = items.Count > take || total > take;
        if (items.Count > take)
        {
            items.RemoveAt(take);
        }
        return new McpListResult<T>(items, truncated, total);
    }
}
