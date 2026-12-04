namespace QuroErp.Application.Common;

/// <summary>
/// The signed-in user may not do this, whatever the screen permission says (for example work only a system admin does, BC-BR-322).
/// The API returns 403 with code and args.
/// </summary>
public sealed class ForbiddenException(string code, params object[] args) : Exception($"{code}: {string.Join(", ", args)}")
{
    public string Code { get; } = code;

    public IReadOnlyList<object> Args { get; } = args;
}
