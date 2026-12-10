using System.Collections.Concurrent;
using Quro.Grid.Data;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Auth;

namespace QuroErp.Web.Common;

/// <summary>
/// Code lists as data sets for combo boxes and grid combo columns, read once per company, code Major and language and shared
/// by the screens of a circuit (qurogrid-integration.md 10 "공통코드 콤보"). The stored value is the minor_code. Each company
/// has its own codes (TASK-CORE-091), so the signed-in company is part of the key.
/// </summary>
/// <param name="tokens">The signed-in session; null where there is none (component tests), which keys every list as no company.</param>
public sealed class CodeDataSets(CodeApiClient codes, AccessTokenProvider? tokens = null)
{
    private readonly ConcurrentDictionary<(long? Company, string Major, string Lang), Task<QuroDataSet<CodeItemDto>>> _sets = new();

    /// <summary>The codes of a Major in a language. A failed read is not kept, so the next screen reads again.</summary>
    public async Task<QuroDataSet<CodeItemDto>> GetAsync(string major, string lang)
    {
        var key = (tokens is null ? null : await tokens.GetCompanyIdAsync(), major, lang);
        return await _sets.GetOrAdd(key, ReadAsync);
    }

    private async Task<QuroDataSet<CodeItemDto>> ReadAsync((long? Company, string Major, string Lang) key)
    {
        var (_, major, lang) = key;
        try
        {
            var set = new QuroDataSet<CodeItemDto>();
            set.Load(await codes.GetAsync(major, lang, CancellationToken.None));
            return set;
        }
        catch
        {
            _sets.TryRemove(key, out _);
            throw;
        }
    }
}
