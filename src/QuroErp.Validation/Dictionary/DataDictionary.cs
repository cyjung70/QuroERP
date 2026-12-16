using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuroErp.Validation.Dictionary;

/// <summary>
/// The data dictionary (data-dictionary.md): the only place that sets field lengths and decimal places. <see cref="Default"/>
/// reads <c>Dictionary/domains.json</c> and <c>Dictionary/fields.json</c>, embedded in this library, so the screens and the
/// API read the same files.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711", Justification = "Named after the data dictionary of data-dictionary.md; it is not a collection type.")]
public sealed class DataDictionary
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<DataDictionary> DefaultDictionary = new(LoadEmbedded);

    private readonly Dictionary<string, DataDomain> _domains;
    private readonly Dictionary<string, DataField> _columns;
    private readonly Dictionary<string, DataDomain> _fieldDomains;

    private DataDictionary(IReadOnlyList<DataDomain> domains, IReadOnlyList<DataField> fields)
    {
        Domains = domains;
        Fields = fields;
        _domains = new Dictionary<string, DataDomain>(StringComparer.Ordinal);
        foreach (var domain in domains)
        {
            Check(domain);
            if (!_domains.TryAdd(domain.Name, domain))
            {
                throw new InvalidDataException($"Domain {domain.Name} appears twice.");
            }
        }

        _columns = new Dictionary<string, DataField>(StringComparer.Ordinal);
        _fieldDomains = new Dictionary<string, DataDomain>(StringComparer.Ordinal);
        foreach (var field in fields)
        {
            if (string.IsNullOrWhiteSpace(field.Column) || string.IsNullOrWhiteSpace(field.Field))
            {
                throw new InvalidDataException("A field needs a column and a field name.");
            }
            if (!_domains.TryGetValue(field.Domain ?? "", out var domain))
            {
                throw new InvalidDataException($"Field {field.Column} names the unknown domain {field.Domain}.");
            }
            if (!_columns.TryAdd(field.Column, field))
            {
                throw new InvalidDataException($"Column {field.Column} appears twice.");
            }
            // The same field name means the same thing, so it keeps one domain in every table (data-dictionary.md 1)
            if (_fieldDomains.TryGetValue(field.Field, out var other) && other.Name != domain.Name)
            {
                throw new InvalidDataException($"Field {field.Field} has the domains {other.Name} and {domain.Name}.");
            }
            _fieldDomains[field.Field] = domain;
        }
    }

    /// <summary>The dictionary embedded in this library.</summary>
    public static DataDictionary Default => DefaultDictionary.Value;

    public IReadOnlyList<DataDomain> Domains { get; }

    public IReadOnlyList<DataField> Fields { get; }

    /// <summary>Reads a dictionary from the JSON of domains.json and fields.json.</summary>
    public static DataDictionary Load(Stream domains, Stream fields)
    {
        ArgumentNullException.ThrowIfNull(domains);
        ArgumentNullException.ThrowIfNull(fields);
        var domainFile = JsonSerializer.Deserialize<DomainFile>(domains, JsonOptions)
            ?? throw new InvalidDataException("domains.json is empty.");
        var fieldFile = JsonSerializer.Deserialize<FieldFile>(fields, JsonOptions)
            ?? throw new InvalidDataException("fields.json is empty.");
        return new DataDictionary(domainFile.Domains ?? [], fieldFile.Fields ?? []);
    }

    /// <summary>Returns the domain <paramref name="name"/>; throws when the dictionary does not have it.</summary>
    public DataDomain GetDomain(string name) =>
        TryGetDomain(name, out var domain) ? domain : throw new KeyNotFoundException($"The data dictionary has no domain {name}.");

    public bool TryGetDomain(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DataDomain? domain) =>
        _domains.TryGetValue(name, out domain);

    /// <summary>Returns the field of the column <c>&lt;table&gt;.&lt;column&gt;</c>, or null.</summary>
    public DataField? FindColumn(string column) => _columns.GetValueOrDefault(column);

    /// <summary>Returns the domain of the field name (glossary camelCase); throws when no column has that field name.</summary>
    public DataDomain GetFieldDomain(string field) =>
        TryGetFieldDomain(field, out var domain) ? domain : throw new KeyNotFoundException($"The data dictionary has no field {field}.");

    public bool TryGetFieldDomain(string field, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out DataDomain? domain) =>
        _fieldDomains.TryGetValue(field, out domain);

    /// <summary>
    /// Returns the length of the text field <paramref name="field"/> (glossary camelCase). Domain length checks read it, so they
    /// do not keep their own numbers (data-dictionary.md 3).
    /// </summary>
    /// <exception cref="KeyNotFoundException">No column has that field name.</exception>
    /// <exception cref="InvalidOperationException">The field is not a text field.</exception>
    public int LengthOf(string field)
    {
        var domain = GetFieldDomain(field);
        return domain.IsText ? domain.Length!.Value : throw new InvalidOperationException($"The field {field} is not a text field.");
    }

    private static void Check(DataDomain domain)
    {
        if (string.IsNullOrWhiteSpace(domain.Name))
        {
            throw new InvalidDataException("A domain needs a name.");
        }
        var valid = domain.Type switch
        {
            DataDomain.Varchar => domain.Length > 0 && domain.Precision is null && domain.Scale is null,
            DataDomain.Numeric => domain.Precision > 0 && domain.Scale >= 0 && domain.Scale <= domain.Precision && domain.Length is null,
            _ => false,
        };
        if (!valid)
        {
            throw new InvalidDataException(
                $"Domain {domain.Name} needs a varchar length, or a numeric precision and scale (scale not above precision).");
        }
    }

    private static DataDictionary LoadEmbedded()
    {
        var assembly = typeof(DataDictionary).Assembly;
        using var domains = Open(assembly, "Dictionary/domains.json");
        using var fields = Open(assembly, "Dictionary/fields.json");
        return Load(domains, fields);
    }

    private static Stream Open(Assembly assembly, string name) =>
        assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The resource {name} is missing.");

    private sealed record DomainFile(List<DataDomain>? Domains);

    private sealed record FieldFile(List<DataField>? Fields);
}
