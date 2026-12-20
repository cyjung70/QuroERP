namespace QuroErp.Validation.Dictionary;

/// <summary>
/// A data dictionary field (data-dictionary.md 1): the column <c>&lt;table&gt;.&lt;column&gt;</c>, its field name (glossary
/// camelCase) and its domain.
/// </summary>
public sealed record DataField(string Column, string Field, string Domain);
