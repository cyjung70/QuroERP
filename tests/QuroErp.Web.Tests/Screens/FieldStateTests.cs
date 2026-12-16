using System.Text.RegularExpressions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Tests.Screens;

/// <summary>
/// Field states and shared parts of the design system (ui-components.md 1-3, 7; entry-frame.md 3, 7): error over required,
/// the help line linked to the input, attached buttons with a name, and the parts' CSS from the tokens only (TASK-CORE-122).
/// </summary>
public partial class FieldStateTests : ScreenContext
{
    private static readonly CodeItemDto[] Kinds = [new("N", "일반"), new("U", "긴급"), new("S", "견본")];

    [Fact, Trait("Id", "CORE-122-WT-01")]
    public void ErrorWinsOverRequired_AndTheRequiredFieldHasNoLeftMarker()
    {
        var required = Render<QuroText>(p => p.Add(x => x.Label, "공급자").Add(x => x.Required, true).Add(x => x.TestId, "f"));
        var error = Render<QuroText>(p => p.Add(x => x.Label, "공급자").Add(x => x.Required, true).Add(x => x.Error, "공급자를 넣으세요.")
            .Add(x => x.TestId, "f"));

        var requiredField = required.Find(".q-field");
        requiredField.ClassList.Should().Contain("q-field--required").And.NotContain("q-field--error");
        required.Find(".q-field__label .q-field__req").TextContent.Should().Be("*");
        var errorField = error.Find(".q-field");
        errorField.ClassList.Should().Contain("q-field--error").And.NotContain("q-field--required");
        error.Find(".q-field__label .q-field__req").TextContent.Should().Be("*", "the label still says the field is required");
    }

    [Fact, Trait("Id", "CORE-122-WT-01")]
    public void LockedField_IsReadOnly_UnlessItHasAnError()
    {
        var locked = Render<QuroNumber>(p => p.Add(x => x.Label, "금액").Add(x => x.LockMode, LockMode.Always));
        var lockedWithError = Render<QuroNumber>(p => p.Add(x => x.Label, "금액").Add(x => x.LockMode, LockMode.Always).Add(x => x.Error, "오류"));
        var plain = Render<QuroNumber>(p => p.Add(x => x.Label, "금액"));

        locked.Find(".q-field").ClassList.Should().Contain("q-field--readonly");
        lockedWithError.Find(".q-field").ClassList.Should().Contain("q-field--error").And.NotContain("q-field--readonly");
        plain.Find(".q-field").ClassList.Should().NotContain(["q-field--required", "q-field--readonly", "q-field--error"]);
        plain.Find("input").ClassList.Should().Contain("q-mono");
    }

    [Theory, Trait("Id", "CORE-122-WT-02")]
    [InlineData("text")]
    [InlineData("number")]
    [InlineData("date")]
    [InlineData("select")]
    public void ErrorReason_IsOnTheHelpLine_LinkedToTheInput(string kind)
    {
        const string Reason = "값을 확인하세요.";
        IRenderedComponent<IComponent> page = kind switch
        {
            "text" => Render<QuroText>(p => p.Add(x => x.Label, "L").Add(x => x.Error, Reason).Add(x => x.TestId, "po-header-x")),
            "number" => Render<QuroNumber>(p => p.Add(x => x.Label, "L").Add(x => x.Error, Reason).Add(x => x.TestId, "po-header-x")),
            "date" => Render<QuroDate>(p => p.Add(x => x.Label, "L").Add(x => x.Error, Reason).Add(x => x.TestId, "po-header-x")),
            _ => Render<QuroSelect>(p => p.Add(x => x.Label, "L").Add(x => x.Options, Kinds).Add(x => x.Error, Reason).Add(x => x.TestId, "po-header-x")),
        };

        var input = page.Find("[data-testid=po-header-x]");
        var help = page.Find("[data-testid=po-header-x-help]");
        input.GetAttribute("aria-invalid").Should().Be("true");
        input.GetAttribute("aria-describedby").Should().Be(help.Id);
        help.ClassList.Should().Contain("q-field__help");
        help.TextContent.Should().Be(Reason);
        input.Closest(".q-field__box").Should().NotBeNull("the input sits in the field box");
    }

    [Fact, Trait("Id", "CORE-122-WT-02")]
    public void WithoutErrorOrHelp_ThereIsNoHelpLine_AndTheInputIsNotInvalid()
    {
        var page = Render<QuroText>(p => p.Add(x => x.Label, "L").Add(x => x.Required, true).Add(x => x.TestId, "x"));

        page.FindAll(".q-field__help").Should().BeEmpty();
        page.Find("[data-testid=x]").HasAttribute("aria-invalid").Should().BeFalse();
        page.Find("[data-testid=x]").HasAttribute("aria-describedby").Should().BeFalse();
    }

    [Fact, Trait("Id", "CORE-122-WT-02")]
    public void Guidance_IsOnTheHelpLine_UntilThereIsAnError()
    {
        var page = Render<QuroText>(p => p.Add(x => x.Label, "L").Add(x => x.Help, "안내").Add(x => x.TestId, "x"));

        page.Find("[data-testid=x-help]").TextContent.Should().Be("안내");
        page.Find("[data-testid=x]").GetAttribute("aria-describedby").Should().Be(page.Find("[data-testid=x-help]").Id);
        page.Find("[data-testid=x]").HasAttribute("aria-invalid").Should().BeFalse();

        page.Render(p => p.Add(x => x.Error, "오류"));

        page.Find("[data-testid=x-help]").TextContent.Should().Be("오류");
    }

    [Fact, Trait("Id", "CORE-122-WT-03")]
    public void AttachedButton_SitsInTheBox_AndIconOnlyHasAnAriaLabel()
    {
        var clicked = 0;
        var page = Render<QuroText>(p => p.Add(x => x.Label, "공급자").Add(x => x.TestId, "v")
            .Add(x => x.BoxButton, (RenderFragment)(b =>
            {
                b.OpenComponent<QuroBoxButton>(0);
                b.AddComponentParameter(1, nameof(QuroBoxButton.AriaLabel), "공급자 찾기");
                b.AddComponentParameter(2, nameof(QuroBoxButton.Icon), "search");
                b.AddComponentParameter(3, nameof(QuroBoxButton.TestId), "v-lookup");
                b.AddComponentParameter(4, nameof(QuroBoxButton.OnClick), EventCallback.Factory.Create(this, () => clicked++));
                b.CloseComponent();
            })));

        var button = page.Find("[data-testid=v-lookup]");
        button.ParentElement!.ClassList.Should().Contain("q-field__box");
        button.PreviousElementSibling!.GetAttribute("data-testid").Should().Be("v", "no gap or element between the box and the button");
        button.ClassList.Should().Contain("q-box-btn");
        button.GetAttribute("aria-label").Should().Be("공급자 찾기");
        button.GetAttribute("type").Should().Be("button");
        button.TextContent.Trim().Should().BeEmpty();
        button.Click();
        clicked.Should().Be(1);
    }

    [Fact, Trait("Id", "CORE-122-WT-03")]
    public void CodeSelect_PassesTheErrorAndTheAttachedButton()
    {
        var page = Render<QuroSelect>(p => p.Add(x => x.Label, "L").Add(x => x.Options, Kinds).Add(x => x.Required, true).Add(x => x.Error, "오류")
            .Add(x => x.BoxButton, (RenderFragment)(b => b.AddMarkupContent(0, "<button class=\"q-box-btn\" aria-label=\"찾기\"></button>"))));

        page.Find(".q-field").ClassList.Should().Contain("q-field--error");
        page.Find(".q-field__box > .q-box-btn").GetAttribute("aria-label").Should().Be("찾기");
    }

    [Fact, Trait("Id", "CORE-122-WT-04")]
    public void RadioGroup_MarksThePickedPill_AndSetsTheValue()
    {
        string? value = "U";
        var page = Render<QuroRadioGroup>(p => p.Add(x => x.Label, "발주 구분").Add(x => x.Options, Kinds).Add(x => x.Value, value)
            .Add(x => x.ValueChanged, (string? v) => value = v).Add(x => x.Required, true).Add(x => x.TestId, "kind"));

        page.Find("[data-testid=kind]").ClassList.Should().Contain(["q-field", "q-radio", "q-field--required"]);
        page.FindAll(".q-radio__option--selected").Should().ContainSingle().Which.TextContent.Trim().Should().Be("긴급");
        page.Find("[data-testid=kind-s]").Change(true);
        value.Should().Be("S");
    }

    [Fact, Trait("Id", "CORE-122-WT-04")]
    public void Segmented_PressesThePickedView_AndReportsAChange()
    {
        string? picked = null;
        var page = Render<QuroSegmented>(p => p.Add(x => x.Options, [new SegmentOption("input", "입력"), new SegmentOption("review", "검토")])
            .Add(x => x.Value, "input").Add(x => x.ValueChanged, (string v) => picked = v).Add(x => x.AriaLabel, "보기").Add(x => x.TestId, "line-view"));

        page.Find(".q-seg").GetAttribute("role").Should().Be("group");
        page.Find("[data-testid=line-view-input]").GetAttribute("aria-pressed").Should().Be("true");
        page.Find("[data-testid=line-view-review]").GetAttribute("aria-pressed").Should().Be("false");
        page.Find("[data-testid=line-view-review]").Click();
        picked.Should().Be("review");
    }

    [Fact, Trait("Id", "CORE-122-WT-04")]
    public void CountChip_IsNotDrawnAtZero()
    {
        Render<QuroCountChip>(p => p.Add(x => x.Text, "오류").Add(x => x.Count, 0)).Markup.Trim().Should().BeEmpty();
        var chip = Render<QuroCountChip>(p => p.Add(x => x.Text, "오류").Add(x => x.Count, 2).Add(x => x.Kind, CountChipKind.Danger)).Find(".q-chip");

        chip.ClassList.Should().Contain("q-chip--danger");
        chip.TextContent.Should().Contain("오류").And.Contain("2");
    }

    [Theory, Trait("Id", "CORE-122-WT-04")]
    [InlineData(ButtonVariant.Default, "q-btn")]
    [InlineData(ButtonVariant.Primary, "q-btn q-btn--primary")]
    [InlineData(ButtonVariant.Ghost, "q-btn q-btn--ghost")]
    [InlineData(ButtonVariant.Danger, "q-btn q-btn--danger")]
    public void Button_TakesItsVariant_AndShowsTheShortcut(ButtonVariant variant, string css)
    {
        var button = Render<QuroButton>(p => p.Add(x => x.Variant, variant).Add(x => x.Shortcut, "Ctrl+S").Add(x => x.Disabled, true)
            .AddChildContent("저장")).Find("button");

        button.GetAttribute("class").Should().Be(css);
        button.QuerySelector(".q-kbd")!.TextContent.Should().Be("Ctrl+S");
        button.HasAttribute("disabled").Should().BeTrue("a disabled button stays visible");
    }

    [Fact, Trait("Id", "CORE-122-WT-04")]
    public void StatusChip_HasTheDot()
    {
        var chip = Render<QuroStatusChip>(p => p.Add(x => x.Code, "PO").Add(x => x.Kind, ChipKind.Brand).Add(x => x.Text, "승인")).Find(".q-chip");

        chip.ClassList.Should().Contain("q-chip--brand");
        chip.QuerySelector(".q-chip__dot").Should().NotBeNull();
        chip.TextContent.Should().Be("승인");
    }

    [Fact, Trait("Id", "CORE-122-WT-05")]
    public void Tokens_HaveTheFieldStateAliases_AndTheTextTokens()
    {
        var css = Css("quro-tokens.css");

        css.Should().Contain("--q-field-error-bg: var(--q-danger-tint);").And.Contain("--q-field-error-border: var(--q-danger);")
            .And.Contain("--q-field-ai-tint: var(--q-warn-tint);").And.Contain("--q-field-ai-border: var(--q-warn);");
        foreach (var token in new[] { "screen-title", "panel-title", "body", "body-strong", "label", "helper", "num", "num-total" })
        {
            css.Should().Contain($"--text-q-{token}:");
        }
    }

    [Fact, Trait("Id", "CORE-122-WT-05")]
    public void ComponentStyles_UseTokensOnly_AndHaveEveryPart()
    {
        var css = Css("quro-components.css");

        HexColor().Matches(CssComment().Replace(css, "")).Should().BeEmpty("colors come from the tokens");
        css.Should().NotContain("@import");
        foreach (var part in new[]
        {
            ".q-field {", ".q-field__box", ".q-field__label", ".q-field__req", ".q-field__help", ".q-field--required", ".q-field--readonly",
            ".q-field--error", ".q-box-btn {", ".q-btn {", ".q-btn--primary", ".q-btn--ghost", ".q-btn--danger", ".q-chip {", ".q-panel {",
            ".q-totals {", ".q-stat {", ".q-progress {", ".q-seg {", ".q-legend {", ".q-kbd {",
        })
        {
            css.Should().Contain(part);
        }
        // The 2px error border keeps the box size: 1px border plus a 1px inset shadow
        css.Should().Contain("box-shadow: inset 0 0 0 1px var(--q-field-error-border)");
        Css("quro-entry.css").Should().NotContain("inset 3px 0 0 var(--q-field-required)", "the required left marker is gone");
    }

    [Fact, Trait("Id", "CORE-122-WT-05")]
    public void ScreenStyles_HaveNoColorValues()
    {
        var web = Path.Combine(RepositoryRoot(), "src", "QuroErp.Web");
        var files = Directory.GetFiles(web, "*.razor.css", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        files.Where(f => HashColor().IsMatch(CssComment().Replace(File.ReadAllText(f), ""))).Should().BeEmpty();
    }

    private static string Css(string file) => File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "wwwroot", "css", file));

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuroErp.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("QuroErp.slnx was not found.");
    }

    // Hex, rgb() or a named white/black value (not white-space, nor the mask color inside an SVG icon)
    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|\brgba?\(|:\s*(white|black)\s*[;}]")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b")]
    private static partial Regex HashColor();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CssComment();
}
