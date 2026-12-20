namespace QuroErp.Web.Components.Screens;

/// <summary>Kind of a <see cref="QuroButton"/> (ui-components.md 2).</summary>
public enum ButtonVariant
{
    /// <summary>Panel background, line border: most buttons.</summary>
    Default,

    /// <summary>Brand fill: one per screen (save).</summary>
    Primary,

    /// <summary>No background or border: search, view switches.</summary>
    Ghost,

    /// <summary>Danger text and border, not filled: delete, deactivate.</summary>
    Danger,
}

/// <summary>Kind of a <see cref="QuroCountChip"/> (ui-components.md 3).</summary>
public enum CountChipKind
{
    Neutral,
    Brand,
    Ok,
    Warn,
    Danger,

    /// <summary>AI values to confirm (next version).</summary>
    Ai,
}

/// <summary>One view of a <see cref="QuroSegmented"/>: its value (also the test id suffix) and translated text.</summary>
public sealed record SegmentOption(string Value, string Text);

/// <summary>Color of a <see cref="LineStat"/> value (ui-components.md 6): a value that means a problem is danger, a clear one ok.</summary>
public enum StatTone
{
    None,
    Ok,
    Danger,
}

/// <summary>
/// One item of the line summary (<c>q-stat</c>) right of the line panel title (entry-frame.md 5.1): its id (the test id suffix,
/// <c>line-summary-{id}</c>), translated name and formatted value. The screen spec names the items.
/// </summary>
public sealed record LineStat(string Id, string Name, string Value, StatTone Tone = StatTone.None);

/// <summary>The two views of the line panel (entry-frame.md 5.1, ui-components.md 7). A screen state: never saved.</summary>
public static class LineView
{
    /// <summary>Cell colors, active cell, ✎ marks, row commands and key hints.</summary>
    public const string Input = "input";

    /// <summary>Read only, for print and screen sharing: no cell colors, ✎, active cell, row commands or key hints.</summary>
    public const string Review = "review";
}
