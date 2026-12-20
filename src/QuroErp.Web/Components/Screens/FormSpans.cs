using Quro.Grid.Definition;

namespace QuroErp.Web.Components.Screens;

/// <summary>
/// Where the header fields of a screen definition go on the 12-column field grid (entry-frame.md 3): each field's
/// <see cref="FieldDef.GridSpan"/> (<c>span × 12 / form.cols</c>). Only a definition laid out on 12 columns places its fields;
/// with an older definition (<c>form.cols: 4</c>) the fields keep the span the screen gives them, drawn ×3 on 12 columns.
/// </summary>
public sealed class FormSpans
{
    /// <summary>No field placed by a definition.</summary>
    public static readonly FormSpans None = new(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

    private readonly IReadOnlyDictionary<string, int> _spans;

    private FormSpans(IReadOnlyDictionary<string, int> spans) => _spans = spans;

    /// <summary>The spans of the definition's form fields when its form has 12 columns, else <see cref="None"/>.</summary>
    public static FormSpans Of(ScreenDef? screen)
    {
        if (screen?.Form is not { Cols: 12 } form)
        {
            return None;
        }
        var spans = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in form.Fields.Where(f => f.GridSpan is > 0 and <= 12))
        {
            spans[field.Id] = field.GridSpan;
        }
        return new FormSpans(spans);
    }

    /// <summary>
    /// The columns of 12 the field takes, or null when the definition does not place it. The field is the input's bound column
    /// (a record property) or the definition id; case does not matter.
    /// </summary>
    public int? SpanOf(string? field) => field is not null && _spans.TryGetValue(field, out var span) ? span : null;

    /// <summary>The class that puts an element on <paramref name="span"/> of the 12 columns, e.g. <c>quro-gspan-5</c>.</summary>
    public static string ClassOf(int span) => $"quro-gspan-{Math.Clamp(span, 1, 12)}";

    /// <summary>The class of a field the definition places, e.g. a code field's wrapper with its find button; null otherwise.</summary>
    public string? ClassOf(string field) => SpanOf(field) is { } span ? ClassOf(span) : null;
}
