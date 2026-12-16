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
