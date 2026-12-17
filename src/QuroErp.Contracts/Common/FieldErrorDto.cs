namespace QuroErp.Contracts.Common;

/// <summary>
/// One cell error of a 400 response, in the ProblemDetails extension "errors" (validation.md 4, BC-BR-683). The screen moves the
/// list to the cells as it is.
/// </summary>
/// <param name="Row">Line number from 1; 0 is the header.</param>
/// <param name="Column">Field name (camelCase), the screen definition field id.</param>
/// <param name="Value">The value sent, as text; null when empty.</param>
/// <param name="Reason">Resource key (Validation.MaxLength, Validation.Scale, Validation.CodeNotFound …) or error code (BC-E-423).</param>
/// <param name="Args">Values of the placeholders of the reason text.</param>
public sealed record FieldErrorDto(int Row, string Column, string? Value, string Reason, IReadOnlyList<object> Args);
