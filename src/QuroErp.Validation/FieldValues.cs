using System.Collections.Concurrent;
using System.Reflection;

namespace QuroErp.Validation;

/// <summary>
/// Reads the field values of a request or an entity by field name, so a document rule set can check any object. The field name
/// is the property name in camelCase (validation.md 2: the screen definition field id and the DTO field name are the same).
/// Only simple values are read (text, numbers, dates, flags); lists and nested objects are left out, and a caller passes a
/// nested object as one more source.
/// </summary>
public static class FieldValues
{
    private static readonly ConcurrentDictionary<Type, (string Name, PropertyInfo Property)[]> Properties = new();

    /// <summary>
    /// The values of every source by field name. A later source wins over an earlier one for the same field. A source that is a
    /// dictionary of field name → value is taken as it is; null sources are skipped.
    /// </summary>
    public static IReadOnlyDictionary<string, object?> Of(params object?[] sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (source is null)
            {
                continue;
            }
            if (source is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var (name, value) in pairs)
                {
                    values[name] = value;
                }
                continue;
            }
            foreach (var (name, property) in Properties.GetOrAdd(source.GetType(), Read))
            {
                values[name] = property.GetValue(source);
            }
        }
        return values;
    }

    /// <summary>The field name of a property name: its first letter in lower case (CName → cName, ItemCd → itemCd).</summary>
    public static string FieldName(string propertyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);
        return char.ToLowerInvariant(propertyName[0]) + propertyName[1..];
    }

    /// <summary>The property name of a field name: its first letter in upper case (cName → CName), as file headings name it.</summary>
    public static string PropertyName(string fieldName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fieldName);
        return char.ToUpperInvariant(fieldName[0]) + fieldName[1..];
    }

    private static (string, PropertyInfo)[] Read(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && IsSimple(p.PropertyType))
            .Select(p => (FieldName(p.Name), p)),
    ];

    private static bool IsSimple(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateOnly) || t == typeof(TimeOnly)
            || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(Guid);
    }
}
