using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace QuroErp.Web.Tests.Screens;

/// <summary>Brand tokens in wwwroot/css/quro-tokens.css follow entry-frame.md 7 (the logo colour) and keep text readable (TASK-CORE-034).</summary>
public partial class DesignTokenTests
{
    private static readonly string[] OldBrandColors = ["#1d4e89", "#14396a", "#e2ebf7", "#78aaea", "#a5c7f3", "#1b2c44"];

    public static TheoryData<string, string, string, string> BrandValues => new()
    {
        { ":root {", "#0049a8", "#00367d", "#e0eaf8" },
        { ":root:not([data-theme=\"light\"]) {", "#6ea6f5", "#a3c6f8", "#14294a" },
        { ":root[data-theme=\"dark\"] {", "#6ea6f5", "#a3c6f8", "#14294a" },
    };

    [Theory]
    [MemberData(nameof(BrandValues))]
    public void BrandTokens_MatchTheLogoColour_InEveryTheme(string block, string brand, string strong, string tint)
    {
        var tokens = Tokens(block);

        tokens["brand"].Should().Be(brand);
        tokens["brand-strong"].Should().Be(strong);
        tokens["brand-tint"].Should().Be(tint);
    }

    [Theory]
    [InlineData(":root {")]
    [InlineData(":root[data-theme=\"dark\"] {")]
    public void BrandColours_KeepTextAtLeast4_5To1(string block)
    {
        var t = Tokens(block);

        // Save button, title bar, selected row text, focus ring against a selected row
        Contrast(t["on-brand"], t["brand"]).Should().BeGreaterThanOrEqualTo(4.5);
        Contrast(t["on-brand"], t["brand-strong"]).Should().BeGreaterThanOrEqualTo(4.5);
        Contrast(t["ink"], t["brand-tint"]).Should().BeGreaterThanOrEqualTo(4.5);
        Contrast(t["brand"], t["brand-tint"]).Should().BeGreaterThanOrEqualTo(4.5);
    }

    public static TheoryData<string, string, string> FieldValues => new()
    {
        { ":root {", "#fff8dc", "#ffffff" },
        { ":root:not([data-theme=\"light\"]) {", "#2d2a19", "#1a2029" },
        { ":root[data-theme=\"dark\"] {", "#2d2a19", "#1a2029" },
    };

    [Theory, Trait("Id", "CORE-060-WT-01")]
    [MemberData(nameof(FieldValues))]
    public void FieldTokens_AreRequiredYellowAndInputWhite_InEveryTheme(string block, string requiredBg, string input)
    {
        var tokens = Tokens(block);

        tokens["field-required-bg"].Should().Be(requiredBg);
        tokens["field-input"].Should().Be(input);
        tokens.Should().NotContainKey("field-editable");
    }

    [Fact, Trait("Id", "CORE-060-WT-01")]
    public void NothingUsesTheOldEditableFieldToken()
    {
        var web = Path.Combine(RepositoryRoot(), "src", "QuroErp.Web");
        var files = Directory.GetFiles(web, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".css", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        files.Where(f => File.ReadAllText(f).Contains("field-editable", StringComparison.Ordinal)).Should().BeEmpty();
    }

    [Fact]
    public void ComponentStyles_DoNotHardCodeTheOldBrandColours()
    {
        var files = Directory.GetFiles(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web"), "*.css", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        foreach (var file in files)
        {
            var css = File.ReadAllText(file).ToLowerInvariant();
            OldBrandColors.Where(css.Contains).Should().BeEmpty(file);
        }
    }

    [Fact, Trait("Id", "CORE-036-WT-02")]
    public void LoginStyles_UseTokensOnly_InLightAndDark()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "Components", "Pages", "Bc", "Login.razor.css"));

        HexColor().Matches(CssComment().Replace(css, "")).Select(m => m.Value).Should().BeEmpty();
        css.Should().Contain("var(--q-brand)").And.Contain("@media (max-width: 767.98px)").And.Contain(":root[data-theme=\"dark\"] .login-brand");
    }

    [Fact]
    public void LookupButton_UsesTheTextBoxHeight()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "wwwroot", "css", "quro-entry.css"));
        var start = css.IndexOf(".quro-lookup-field > button {", StringComparison.Ordinal);

        start.Should().BeGreaterThanOrEqualTo(0, "the find button needs its own rule (screens.md \"팝업\")");
        css[start..css.IndexOf('}', start)].Should().Contain("height: var(--q-control-h)");
        css.Should().Contain("min-height: var(--q-control-h)", "the text box sets its height from the same token");
    }

    // entry-frame.md 3: the checkbox is in the middle of a text box high area, across and up and down; the date picker button is
    // as high as the text box and sits right after the boxes in the same group, with no gap however wide the field is
    [Fact, Trait("Id", "CORE-078-WT-01")]
    public void CheckboxBox_IsCenteredInATextBoxHighArea_AndTheDateButton_SitsRightNextToTheBox()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "wwwroot", "css", "quro-entry.css"));

        Rule(css, ".quro-checkbox-box {").Should().Contain("display: flex").And.Contain("align-items: center")
            .And.Contain("justify-content: center").And.Contain("min-height: var(--q-control-h)");
        css.Should().NotContain(".quro-field.quro-checkbox {", "the field keeps the label-above layout of other fields");
        Rule(css, ".quro-field .quro-ui-date-toggle {").Should().Contain("position: static").And.Contain("order: 1")
            .And.Contain("flex: none").And.Contain("width: var(--q-control-h)").And.Contain("height: var(--q-control-h)");
        Rule(css, ".quro-field .quro-ui-date {").Should().Contain("align-self: flex-start").And.Contain("gap: 0");
    }

    // QuroGrid 0.6.0-alpha.1 paints empty required cells with a bare .quro-required: the grid takes the app's required yellow,
    // white editable cells leave it alone, and the label "*" (same class name) is scoped to labels with no background
    [Fact, Trait("Id", "CORE-126-WT-03")]
    public void PackageRequiredCells_TakeTheRequiredYellow_AndTheLabelMarkerStaysUnpainted()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "wwwroot", "css", "quro-entry.css"));

        Rule(css, ".quro-grid-host {").Should().Contain("--quro-required-bg: var(--q-field-required-bg)");
        Rule(css, ".quro-grid-entry .quro-body-cell:not(").Should().Contain(".quro-required)");
        Rule(css, ":is(label, legend) .quro-required {").Should().Contain("color: var(--q-field-required)").And.Contain("background: none");
        css.Should().NotMatchRegex(@"(^|\n)\.quro-required\s*\{", "a bare .quro-required rule would also style the package's grid cells");
    }

    // The field grids have 12 columns (QuroGrid 0.6 FieldDef.GridSpan): a field of the old 4 columns takes 3, Span 2 and 4 take 6
    // and 12, so a screen not moved to 12 columns keeps its shape; a locked line grid hides its input row
    [Fact, Trait("Id", "CORE-121-WT-01")]
    public void FieldGrids_HaveTwelveColumns_AndTheOldSpansKeepTheirShape()
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "wwwroot", "css", "quro-entry.css"));

        foreach (var grid in new[] { ".quro-form {", ".quro-entry-header {", ".quro-field-section-body {" })
        {
            Rule(css, grid).Should().Contain("grid-template-columns: repeat(12, minmax(0, 1fr))");
        }
        Rule(css, ":where(.quro-form, .quro-entry-header, .quro-field-section-body) > * {").Should().Contain("grid-column: span 3");
        Rule(css, ".quro-span-2 {").Should().Contain("grid-column: span 6");
        Rule(css, ".quro-span-4 {").Should().Contain("grid-column: span 12");
        for (var span = 1; span <= 12; span++)
        {
            Rule(css, $".quro-gspan-{span} {{").Should().Contain($"grid-column: span {span};");
        }
        Rule(css, ".quro-grid-host:not(.quro-grid-entry) .quro-input-row {").Should().Contain("display: none");
    }

    private static string Rule(string css, string selector)
    {
        var start = css.IndexOf(selector, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"quro-entry.css needs a {selector} rule");
        return css[start..css.IndexOf('}', start)];
    }

    private static Dictionary<string, string> Tokens(string block)
    {
        var css = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "wwwroot", "css", "quro-tokens.css"));
        var start = css.IndexOf(block, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"quro-tokens.css needs a {block} block");
        var body = css[start..css.IndexOf('}', start)];
        return TokenLine().Matches(body).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.ToLowerInvariant());
    }

    // WCAG 2.x contrast ratio of two #rrggbb colours
    private static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        double Channel(int i)
        {
            var c = int.Parse(hex.AsSpan(1 + (i * 2), 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return (0.2126 * Channel(0)) + (0.7152 * Channel(1)) + (0.0722 * Channel(2));
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuroErp.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("QuroErp.slnx was not found.");
    }

    [GeneratedRegex(@"--q-([a-z0-9-]+):\s*(#[0-9a-fA-F]{6})\s*;")]
    private static partial Regex TokenLine();

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|\brgba?\(|\bwhite\b|\bblack\b")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CssComment();
}
