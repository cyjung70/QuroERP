namespace QuroErp.Application.Common;

/// <summary>
/// A file save refused because some rows are wrong; nothing was saved (api.md "파일 올리기"). The API returns 400 with code, args
/// and the error rows in the ProblemDetails extension "errors".
/// </summary>
public sealed class RowErrorsException(string code, IReadOnlyList<object> errors, params object[] args)
    : Exception($"{code}: {errors.Count} error rows")
{
    public string Code { get; } = code;

    public IReadOnlyList<object> Args { get; } = args;

    /// <summary>The error rows, written as JSON.</summary>
    public IReadOnlyList<object> Errors { get; } = errors;
}
