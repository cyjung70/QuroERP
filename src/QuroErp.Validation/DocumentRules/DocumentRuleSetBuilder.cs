using QuroErp.Validation.Dictionary;

namespace QuroErp.Validation.DocumentRules;

/// <summary>
/// Builds a <see cref="DocumentRuleSet"/>. The lengths and decimal places come from the data dictionary columns of the tables the
/// document saves (validation.md 2, data-dictionary.md 1); the set never keeps its own numbers.
/// </summary>
public sealed class DocumentRuleSetBuilder
{
    /// <summary>Domains whose decimal places are a unit price or a quantity (BC-BR-423): an overflow is BC-E-423.</summary>
    private static readonly string[] AppliedScaleDomains = ["UnitPrice", "Quantity"];

    private readonly string _name;
    private readonly DataDictionary _dictionary;
    private readonly List<FieldRule> _header = [];
    private readonly List<FieldRule> _lines = [];

    internal DocumentRuleSetBuilder(string name, DataDictionary dictionary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = name;
        _dictionary = dictionary;
    }

    /// <summary>Every dictionary column of <paramref name="table"/> becomes a header field rule with its domain.</summary>
    public DocumentRuleSetBuilder HeaderTable(string table) => Table(_header, table);

    /// <summary>Every dictionary column of <paramref name="table"/> becomes a line field rule with its domain.</summary>
    public DocumentRuleSetBuilder LineTable(string table) => Table(_lines, table);

    /// <summary>The header field uses the dictionary domain <paramref name="domain"/> instead of its column's.</summary>
    public DocumentRuleSetBuilder HeaderDomain(string field, string domain) => Set(_header, field, r => r with { Domain = DomainOf(domain) });

    /// <summary>The header fields are required.</summary>
    public DocumentRuleSetBuilder HeaderRequired(params string[] fields) => Each(_header, fields, r => r with { Required = true });

    /// <summary>The line fields are required.</summary>
    public DocumentRuleSetBuilder LineRequired(params string[] fields) => Each(_lines, fields, r => r with { Required = true });

    /// <summary>The header field holds a code of the master that <paramref name="codeField"/> names (default: the field itself).</summary>
    public DocumentRuleSetBuilder HeaderCode(string field, string? codeField = null) =>
        Set(_header, field, r => r with { CodeField = codeField ?? field });

    /// <summary>The line field holds a code of the master that <paramref name="codeField"/> names (default: the field itself).</summary>
    public DocumentRuleSetBuilder LineCode(string field, string? codeField = null) =>
        Set(_lines, field, r => r with { CodeField = codeField ?? field });

    /// <summary>A value in the header fields is refused with <paramref name="code"/> (<see cref="FieldChecks.Entered"/>).</summary>
    public DocumentRuleSetBuilder HeaderNotEntered(string code, params string[] fields) =>
        Each(_header, fields, r => r with { NotEnteredCode = code });

    /// <summary>A value in the line fields is refused with <paramref name="code"/> (<see cref="FieldChecks.Entered"/>).</summary>
    public DocumentRuleSetBuilder LineNotEntered(string code, params string[] fields) =>
        Each(_lines, fields, r => r with { NotEnteredCode = code });

    /// <summary>
    /// BC-BR-545: the server calculates the tax amount, so a header or line taxAmt in a save request is refused with
    /// <see cref="DocumentRuleSet.TaxAmountEnteredCode"/>, even when it equals the calculated one.
    /// </summary>
    public DocumentRuleSetBuilder TaxAmountNotEntered() =>
        HeaderNotEntered(DocumentRuleSet.TaxAmountEnteredCode, DocumentRuleSet.TaxAmountField)
            .LineNotEntered(DocumentRuleSet.TaxAmountEnteredCode, DocumentRuleSet.TaxAmountField);

    public DocumentRuleSet Build() => new(_name, [.. _header], [.. _lines]);

    private DocumentRuleSetBuilder Table(List<FieldRule> rules, string table)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        var prefix = table + ".";
        var fields = _dictionary.Fields.Where(f => f.Column.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (fields.Count == 0)
        {
            throw new ArgumentException($"The data dictionary has no column of {table}.", nameof(table));
        }
        foreach (var field in fields)
        {
            var domain = DomainOf(field.Domain);
            var scaleCode = domain.IsNumeric && AppliedScaleDomains.Contains(domain.Name) ? DocumentRuleSet.AppliedScaleCode : null;
            Set(rules, field.Field, r => r with { Domain = domain, ScaleCode = scaleCode });
        }
        return this;
    }

    private DataDomain DomainOf(string name) => _dictionary.GetDomain(name);

    private DocumentRuleSetBuilder Each(List<FieldRule> rules, string[] fields, Func<FieldRule, FieldRule> change)
    {
        foreach (var field in fields)
        {
            Set(rules, field, change);
        }
        return this;
    }

    private DocumentRuleSetBuilder Set(List<FieldRule> rules, string field, Func<FieldRule, FieldRule> change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        var index = rules.FindIndex(r => r.Field == field);
        if (index < 0)
        {
            rules.Add(change(new FieldRule(field, null)));
        }
        else
        {
            rules[index] = change(rules[index]);
        }
        return this;
    }
}
