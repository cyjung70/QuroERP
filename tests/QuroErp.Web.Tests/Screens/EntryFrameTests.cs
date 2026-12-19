using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using QuroErp.Web.Components.Pages.Samples;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Tests.Screens;

/// <summary>
/// The SM entry frame (TASK-CORE-031, entry-frame.md): five parts, command groups, disabled commands, field and row
/// colors, status chip, status commands and shortcuts. Uses the PO Entry sample; the lines are the package grid
/// (TASK-CORE-056).
/// </summary>
public class EntryFrameTests : ScreenContext
{
    private const string Screen = "po-entry";

    private IRenderedComponent<SamplePoEntry> Open(string poNo = "PO2610000001")
    {
        var page = Render<SamplePoEntry>(p => p.Add(x => x.PoNo, poNo));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static DataGridPage<SamplePoLine> Lines(IRenderedComponent<SamplePoEntry> page) =>
        page.DataGrid<SamplePoLine, SamplePoEntry>("po-entry-line");

    private static QuroHeaderDetail<SamplePo, SamplePoLine> Frame(IRenderedComponent<SamplePoEntry> page) =>
        page.FindComponent<QuroHeaderDetail<SamplePo, SamplePoLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<SamplePoEntry> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static Task Shortcut(IRenderedComponent<SamplePoEntry> page, string command)
    {
        var frame = page.FindComponent<QuroHeaderDetail<SamplePo, SamplePoLine>>();
        return frame.InvokeAsync(() => frame.Instance.OnShortcut(command));
    }

    [Fact]
    public void Frame_PartsInOrder_TitleCommandBarHeaderTotalsAuditLines()
    {
        var page = Open();

        // The audit sits at the bottom of the totals panel (entry-frame.md 1 ⑤), above the line panel
        string[] parts = ["title", "toolbar", "header", "totals", "audit", "line"];
        page.FindAll("[data-testid]").Select(e => e.GetAttribute("data-testid"))
            .Where(id => parts.Any(part => id == $"{Screen}-{part}"))
            .Should().Equal(parts.Select(part => $"{Screen}-{part}"));
        page.Find("[data-testid=po-entry-title] .quro-entry-path").TextContent.Should().Be("샘플 > 구매");
    }

    [Fact]
    public void CommandBar_GroupsAndButtons_InFixedOrder()
    {
        var page = Open();

        // No output commands on the sample, so no Output group; View and Delete on the right after the spacer (entry-frame.md 2)
        page.FindAll(".quro-commandbar-group").Select(g => g.GetAttribute("data-group"))
            .Should().Equal("file", "status", "view", "delete");
        page.FindAll("[data-testid=po-entry-toolbar] button").Select(b => b.GetAttribute("data-testid")).Should().Equal(
            "po-entry-toolbar-search", "po-entry-toolbar-new", "po-entry-toolbar-save",
            "po-entry-toolbar-approve", "po-entry-toolbar-show-all-fields", "po-entry-toolbar-delete");
        Button(page, "search").ClassList.Should().Contain("quro-ghost");
        Button(page, "save").ClassList.Should().Contain("quro-primary");
        Button(page, "save").QuerySelector(".q-kbd")!.TextContent.Should().Be("Ctrl+S");
        Button(page, "show-all-fields").ClassList.Should().Contain("quro-ghost");
        Button(page, "delete").ClassList.Should().Contain("quro-danger-text");
        Button(page, "delete").TextContent.Should().Be("발주 삭제");
    }

    [Fact]
    public void LinesTitleRow_TitleViewSwitchRowCommandsHint_ThenTheSummary()
    {
        var page = Render<SamplePoEntry>();

        page.FindAll("[data-testid=po-entry-line-commands] button").Select(b => b.GetAttribute("data-testid")).Should().Equal(
            "po-entry-line-add-row", "po-entry-line-mark-delete", "po-entry-line-restore-row");
        page.Find("[data-testid=po-entry-line-commands]").GetAttribute("role").Should().Be("toolbar");
        Button(page, "add-row").QuerySelector(".q-kbd")!.TextContent.Should().Be("Ctrl+Enter");
        Button(page, "add-row").GetAttribute("aria-keyshortcuts").Should().Be("Control+Enter Control+Insert");

        // entry-frame.md 5.1: title → view switch → row commands → hint → (space) → line summary
        var head = page.Find(".quro-entry-lines-head").Children;
        head[0].TagName.Should().Be("H2");
        head[1].GetAttribute("data-testid").Should().Be("po-entry-line-view");
        head[2].GetAttribute("data-testid").Should().Be("po-entry-line-commands");
        head[3].ClassList.Should().Contain("quro-hint");
        head[4].GetAttribute("data-testid").Should().Be("po-entry-line-summary");
        head[4].QuerySelector("[data-testid=po-entry-line-count]").Should().NotBeNull();
    }

    [Fact]
    public void ViewSwitch_Review_HidesRowCommandsAndKeyHints_AndLocksTheGrid_InputShowsThemAgain()
    {
        var page = Open();
        page.Find("[data-testid=po-entry-line-view-input]").GetAttribute("aria-pressed").Should().Be("true");
        page.FindAll("[data-testid=po-entry-line-legend-keys]").Should().HaveCount(1);

        page.Find("[data-testid=po-entry-line-view-review]").Click();

        page.Find("[data-testid=po-entry-line-view-review]").GetAttribute("aria-pressed").Should().Be("true");
        Frame(page).View.Should().Be(LineView.Review);
        page.FindAll("[data-testid=po-entry-line-commands]").Should().BeEmpty();
        page.FindAll("[data-testid=po-entry-line-legend-keys]").Should().BeEmpty();
        // The three cell color names stay; the grid is read-only with no edit marks
        page.FindAll("[data-testid=po-entry-line-legend] .q-legend__swatch").Should().HaveCount(3);
        page.Find("[data-testid=po-entry-line]").ClassList.Should().Contain("quro-grid-review").And.NotContain("quro-grid-entry");
        Lines(page).IsReadOnly(0, "qty").Should().BeTrue();
        Frame(page).Lines.HasChanges.Should().BeFalse();

        page.Find("[data-testid=po-entry-line-view-input]").Click();

        page.FindAll("[data-testid=po-entry-line-commands]").Should().HaveCount(1);
        page.Find("[data-testid=po-entry-line]").ClassList.Should().Contain("quro-grid-entry");
    }

    [Fact]
    public async Task ViewSwitch_Review_IgnoresTheRowShortcuts()
    {
        var page = Open();
        page.Find("[data-testid=po-entry-line-view-review]").Click();

        await Shortcut(page, "add-row");

        Lines(page).Rows.Should().HaveCount(2);
    }

    [Fact]
    public void LineCount_LeavesOutLinesMarkedForDelete()
    {
        var page = Open();
        Lines(page).Select(0);

        Button(page, "mark-delete").Click();

        page.Find($"[data-testid={Screen}-line-count]").TextContent.Should().Be("1줄");
    }

    [Fact]
    public void DeleteButton_SitsAtTheRightEnd_AfterShowAllFields()
    {
        var page = Open();

        var bar = page.Find($"[data-testid={Screen}-toolbar]").Children;
        bar[^1].GetAttribute("data-group").Should().Be("delete");
        bar[^2].ClassList.Should().Contain("quro-commandbar-sep");
        bar[^3].GetAttribute("data-group").Should().Be("view");
        bar.Select(e => e.ClassName).Should().Contain("quro-commandbar-spacer");
        Array.IndexOf([.. bar.Select(e => e.ClassName)], "quro-commandbar-spacer").Should().Be(bar.Length - 4);
    }

    [Fact]
    public void HeaderAndTotalsPanels_HaveTitles_AndTheLegendShowsTheCellColorsAndKeys()
    {
        var page = Open();

        page.Find($"[data-testid={Screen}-totals]").ParentElement!.QuerySelector(".q-panel__title")!.TextContent.Should().Be("합계");
        page.Find($"[data-testid={Screen}-totals]").ParentElement!.QuerySelector($"[data-testid={Screen}-audit]").Should().NotBeNull();
        page.Find($"[data-testid={Screen}-header] .quro-entry-header").Should().NotBeNull();
        var legend = page.Find($"[data-testid={Screen}-line-legend]");
        legend.TextContent.Should().Contain("필수 입력").And.Contain("입력 칸").And.Contain("자동 계산·조회");
        legend.QuerySelectorAll(".q-kbd").Select(k => k.TextContent).Should().Contain(["Enter", "Ctrl+D", "F4", "Ctrl+Enter", "Ctrl+Delete"]);
    }

    [Fact]
    public void NewDocument_ShowsNewDocument_NoChip_EmptyAudit_AndDisablesSavedOnlyCommands()
    {
        var page = Render<SamplePoEntry>();

        page.Find("[data-testid=po-entry-doc-no]").TextContent.Should().Be("새 문서");
        page.FindAll("[data-testid=po-entry-status-chip]").Should().BeEmpty();
        page.Find("[data-testid=po-entry-audit]").TextContent.Trim().Should().BeEmpty();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue();
        Button(page, "mark-delete").HasAttribute("disabled").Should().BeTrue();
        Button(page, "restore-row").HasAttribute("disabled").Should().BeTrue();
        Button(page, "save").HasAttribute("disabled").Should().BeFalse();
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("공급자를 먼저 고르세요.");
    }

    [Fact, Trait("Id", "CORE-060-WT-02")]
    public void Fields_ColorClasses_FollowRequiredAndLockMode()
    {
        var page = Render<SamplePoEntry>();

        // Required = input + required (light yellow), other input = input (white), locked = read-only (gray)
        Field(page, "vendor-code").ClassList.Should().Contain(["quro-field-input", "quro-field-required"]).And.NotContain("quro-field-readonly");
        Field(page, "vendor-name").ClassList.Should().Contain("quro-field-readonly").And.Contain("quro-span-2")
            .And.NotContain("quro-field-input");
        Field(page, "vendor-message").ClassList.Should().Contain("quro-field-input").And.Contain("quro-span-4")
            .And.NotContain("quro-field-required");
    }

    private static AngleSharp.Dom.IElement Field(IRenderedComponent<SamplePoEntry> page, string prop) =>
        page.Find($"[data-testid=po-entry-header-{prop}]").Closest(".quro-field")!;

    [Fact]
    public void AddRow_InsertsBelowSelectedLine_AndSelectsIt()
    {
        var page = Open();
        var lines = Lines(page);
        lines.Select(0);

        Button(page, "add-row").Click();

        lines.Column("itemCode").Should().Equal("COMIX010", "", "KBD10001");
        var added = lines.KeyOf(1);
        Frame(page).Lines.CurrentRowKey.Should().Be(added);
        Frame(page).Lines.GetState(added).Should().Be(Quro.Grid.Data.RowState.Inserted);
    }

    [Fact]
    public void MarkDelete_NewLine_IsRemovedAtOnce_ASavedLineIsMarkedAndUnmarked()
    {
        var page = Open();
        var lines = Lines(page);
        Button(page, "add-row").Click();

        Button(page, "mark-delete").Click();

        lines.Rows.Should().HaveCount(2);
        Frame(page).Lines.HasChanges.Should().BeFalse();

        lines.Select(0);
        Button(page, "mark-delete").Click();
        Frame(page).Lines.GetState(lines.KeyOf(0)).Should().Be(Quro.Grid.Data.RowState.Deleted);
        Button(page, "mark-delete").GetAttribute("aria-pressed").Should().Be("true");
        Button(page, "mark-delete").Click();
        Frame(page).Lines.HasChanges.Should().BeFalse();
    }

    [Fact]
    public void Approve_ShowsChip_LocksDocument_AndDisablesBlockedCommands()
    {
        var page = Open();
        page.Find("[data-testid=po-entry-status-chip] .quro-chip").ClassList.Should().Contain("quro-chip-neutral");

        Button(page, "approve").Click();

        Confirm.Questions.Should().Equal("발주를 승인할까요?");
        var chip = page.Find("[data-testid=po-entry-status-chip] .quro-chip");
        chip.GetAttribute("data-status").Should().Be("AP");
        chip.ClassList.Should().Contain("quro-chip-brand");
        chip.TextContent.Should().Be("승인");
        foreach (var action in new[] { "save", "add-row", "mark-delete", "restore-row", "approve", "delete" })
        {
            Button(page, action).HasAttribute("disabled").Should().BeTrue(action);
        }
        Field(page, "vendor-code").ClassList.Should().Contain("quro-field-readonly");
        Lines(page).IsReadOnly(0, "qty").Should().BeTrue("an approved PO's lines are locked");
        Lines(page).Edit(0, "qty", "9").Should().BeFalse();
        PoStore.FindPo("PO2610000001")!.Value.Po.Status.Should().Be(SamplePoStore.Approved);
    }

    [Fact]
    public void StatusCommand_WithUnsavedChanges_AsksToSaveFirst()
    {
        var page = Open();
        Lines(page).Edit(0, "qty", "9");

        Button(page, "approve").Click();

        var message = page.Find("[data-testid=po-entry-message]");
        message.TextContent.Should().Be("변경 내용을 먼저 저장하세요.");
        message.GetAttribute("data-level").Should().Be("warn");
        Confirm.Questions.Should().BeEmpty();
        PoStore.FindPo("PO2610000001")!.Value.Po.Status.Should().Be(SamplePoStore.Draft);
    }

    [Fact]
    public void SaveLoadedDocument_ShowsRevisionAndAudit()
    {
        var page = Open();
        page.FindAll("[data-testid=po-entry-revision]").Should().BeEmpty();

        Lines(page).Edit(0, "qty", "3");
        Button(page, "save").Click();

        page.Find("[data-testid=po-entry-revision]").TextContent.Should().Be("Rev. 1");
        page.Find("[data-testid=po-entry-audit]").TextContent.Should().Contain("수정").And.Contain("sample");
        page.Find("[data-testid=po-entry-message]").GetAttribute("data-level").Should().Be("info");
    }

    [Fact]
    public void Address_WithDocumentNumber_OpensDocument_UnknownNumber_ShowsNoData()
    {
        Open().Find("[data-testid=po-entry-doc-no]").TextContent.Should().Be("PO2610000001");

        var unknown = Render<SamplePoEntry>(p => p.Add(x => x.PoNo, "PO0000000000"));

        unknown.Find("[data-testid=po-entry-doc-no]").TextContent.Should().Be("새 문서");
        unknown.Find("[data-testid=po-entry-message]").TextContent.Should().Be("조회된 내용이 없습니다.");
    }

    [Fact]
    public void Search_WithUnsavedChanges_AsksBeforeOpeningDialog()
    {
        var page = Open();
        Lines(page).Edit(0, "qty", "9");
        Confirm.Answer = false;

        Button(page, "search").Click();

        Confirm.Questions.Should().ContainSingle();
        page.FindAll("[data-testid=po-entry-find]").Should().BeEmpty();
    }

    // The input row below the last line (QuroGrid 0.6, entry-frame.md 5.2) is not a line: it is not in the data set, the line count
    // or the totals row until a value is committed in it, which makes a real line and a new input row
    [Fact, Trait("Id", "CORE-121-UT-02")]
    public void InputRow_IsNotALine_UntilAValueIsCommittedInIt()
    {
        var page = Open();
        var lines = Lines(page);
        var data = page.FindComponent<QuroLineGrid<SamplePoLine>>().Instance.Data;
        var total = lines.FooterText("amount");

        lines.InputRow.Should().NotBeNull();
        lines.InputRow!.QuerySelector(".quro-input-hint")!.TextContent.Should().Be("품목 코드 또는 F4");
        data.RowKeys.Should().HaveCount(2);
        page.Find($"[data-testid={Screen}-line-count]").TextContent.Should().Contain("2");

        var key = lines.CommitNewRow("fob", "2");

        key.Should().NotBeNull().And.NotBe(0, "0 is the input row: a value makes a real line");
        page.WaitForAssertion(() => lines.Rows.Should().HaveCount(3));
        data.RowKeys.Should().HaveCount(3);
        lines.FooterText("amount").Should().Be(total, "the new line has no quantity yet");
        lines.InputRow.Should().NotBeNull("a new input row follows the new line");
        lines.Edit(2, "qty", "3").Should().BeTrue();
        lines.Text(2, "amount").Should().Be("6.00");
        page.Find($"[data-testid={Screen}-line-count]").TextContent.Should().Contain("3");
    }

    // Ctrl+D copies the value of the row above into the cell (QuroGrid FillDown) and the rules run as for typing it
    [Fact, Trait("Id", "CORE-121-UT-03")]
    public void CtrlD_CopiesTheValueAbove_AndRecalculatesTheLine()
    {
        var page = Open();
        var lines = Lines(page);
        lines.Edit(0, "qty", "7").Should().BeTrue();

        lines.FillDown(1, "qty").Should().BeTrue();

        page.WaitForAssertion(() => lines.Text(1, "qty").Should().Be("7.00"));
        var fob = decimal.Parse(lines.Text(1, "fob"), System.Globalization.CultureInfo.InvariantCulture);
        lines.Text(1, "amount").Should().Be((7m * fob).ToString("N2", System.Globalization.CultureInfo.InvariantCulture));
    }

    // Entry view: ✎ on the editable column titles and a live input row; once the order is locked neither (entry-frame.md 5.1)
    [Fact, Trait("Id", "CORE-121-UT-04")]
    public void LockedLines_ShowNoEditMarks_AndKeepTheInputRowReadOnlyAndHidden()
    {
        var page = Open();
        var lines = Lines(page);
        lines.EditMarkedFields.Should().Equal("itemCode", "qty", "fob");
        page.Find("[data-testid=po-entry-line]").ClassList.Should().Contain("quro-grid-entry");

        Button(page, "approve").Click();

        page.WaitForAssertion(() => lines.EditMarkedFields.Should().BeEmpty());
        page.Find("[data-testid=po-entry-line]").ClassList.Should().NotContain("quro-grid-entry", "the CSS hides the input row of a locked grid");
        lines.InputRow!.QuerySelectorAll("[data-field]").Should().OnlyContain(c => c.GetAttribute("aria-readonly") == "true");
        lines.CommitNewRow("fob", "2").Should().BeNull();
        lines.Rows.Should().HaveCount(2);
    }

    // A 12-column definition places the header fields by FieldDef.GridSpan; an older 4-column one leaves them to the screen
    [Fact, Trait("Id", "CORE-121-UT-05")]
    public void FormSpans_ComeFromATwelveColumnDefinitionOnly()
    {
        var order = FormSpans.Of(QuroErp.Web.Common.ScreenDefinitions.Shared.Get("mm.purchase-order.entry"));
        order.SpanOf("vendorName").Should().Be(5);
        order.SpanOf("VendorName").Should().Be(5, "an input names its record property");
        order.SpanOf("remarks").Should().Be(12);
        order.SpanOf("id").Should().BeNull("a hidden field takes no place");
        order.ClassOf("paymentTerms").Should().Be("quro-gspan-5");

        var sample = FormSpans.Of(QuroErp.Web.Common.ScreenDefinitions.Shared.Get("samples.po.entry"));
        sample.SpanOf("vendorMessage").Should().BeNull();

        var page = Open();
        page.Find("[data-testid=po-entry-header-vendor-message]").Closest(".quro-field")!.ClassList.Should().Contain("quro-span-4");
    }

    [Fact]
    public async Task Shortcuts_RunEnabledCommands_AndIgnoreDisabledOnes()
    {
        var page = Open();
        // The browser ignores a key for a frame whose root is hidden; bUnit runs no JavaScript, so this only checks it gets the root
        JSInterop.VerifyInvoke("quroEntryShortcuts").Arguments[1].Should().BeOfType<ElementReference>();

        await Shortcut(page, "add-row");
        Lines(page).Rows.Should().HaveCount(3);
        await Shortcut(page, "mark-delete");
        Lines(page).Rows.Should().HaveCount(2);
        await Shortcut(page, "search");
        page.FindAll("[data-testid=po-entry-find]").Should().ContainSingle();

        page.Find("[data-testid=po-entry-find-close]").Click();
        Button(page, "approve").Click();
        await Shortcut(page, "add-row");
        Lines(page).Rows.Should().HaveCount(2);
    }

    [Fact]
    public void LockedLine_CannotBeEdited_OrMarked()
    {
        var store = new SampleStore();
        var page = Render<QuroHeaderDetail<SampleOrder, SampleLine>>(p => p
            .Add(x => x.Title, "T")
            .Add(x => x.TestId, "t")
            .Add(x => x.Definition, "samples.order.entry")
            .Add(x => x.HeaderFields, (RenderFragment<SampleOrder>)(_ => _ => { }))
            .Add(x => x.FindColumns, (RenderFragment)(_ => { }))
            .Add(x => x.Find, _ => Task.FromResult<IReadOnlyList<SampleOrder>>([]))
            .Add(x => x.Load, _ => Task.FromResult<HeaderLines<SampleOrder, SampleLine>?>(null))
            .Add(x => x.Initial, () => Task.FromResult(store.FindOrder("SO2610000001") is { } o
                ? new HeaderLines<SampleOrder, SampleLine>(o.Order, o.Lines) : null))
            .Add(x => x.Create, () => new SampleOrder())
            .Add(x => x.CreateLine, _ => new SampleLine())
            .Add(x => x.Save, (o, _, _) => Task.FromResult(new HeaderLines<SampleOrder, SampleLine>(o, [])))
            .Add(x => x.IsLineLocked, l => l.ItemCode == "A100"));
        var lines = page.DataGrid<SampleLine, QuroHeaderDetail<SampleOrder, SampleLine>>("t-line");
        page.WaitForAssertion(() => lines.Rows.Should().HaveCount(2));

        lines.Edit(0, "qty", "9").Should().BeFalse();
        lines.Edit(1, "qty", "9").Should().BeTrue();
        lines.Select(0);
        page.Find("[data-testid=t-line-mark-delete]").HasAttribute("disabled").Should().BeTrue();
        lines.Select(1);
        page.Find("[data-testid=t-line-mark-delete]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact, Trait("Rule", "MM-BR-107")]
    public void ReadOnlyLine_CannotBeEdited_ButCanBeMarked()
    {
        var store = new SampleStore();
        var page = Render<QuroHeaderDetail<SampleOrder, SampleLine>>(p => p
            .Add(x => x.Title, "T")
            .Add(x => x.TestId, "t")
            .Add(x => x.Definition, "samples.order.entry")
            .Add(x => x.HeaderFields, (RenderFragment<SampleOrder>)(_ => _ => { }))
            .Add(x => x.FindColumns, (RenderFragment)(_ => { }))
            .Add(x => x.Find, _ => Task.FromResult<IReadOnlyList<SampleOrder>>([]))
            .Add(x => x.Load, _ => Task.FromResult<HeaderLines<SampleOrder, SampleLine>?>(null))
            .Add(x => x.Initial, () => Task.FromResult(store.FindOrder("SO2610000001") is { } o
                ? new HeaderLines<SampleOrder, SampleLine>(o.Order, o.Lines) : null))
            .Add(x => x.Create, () => new SampleOrder())
            .Add(x => x.CreateLine, _ => new SampleLine())
            .Add(x => x.Save, (o, _, _) => Task.FromResult(new HeaderLines<SampleOrder, SampleLine>(o, [])))
            .Add(x => x.IsLineReadOnly, l => l.ItemCode == "A100"));
        var lines = page.DataGrid<SampleLine, QuroHeaderDetail<SampleOrder, SampleLine>>("t-line");
        page.WaitForAssertion(() => lines.Rows.Should().HaveCount(2));

        lines.Edit(0, "qty", "9").Should().BeFalse();
        lines.Edit(1, "qty", "9").Should().BeTrue();
        lines.Select(0);
        page.Find("[data-testid=t-line-mark-delete]").HasAttribute("disabled").Should().BeFalse("a saved line is deleted and entered again");
    }
}

/// <summary>Totals panel and status chip of the entry frame (entry-frame.md 4, 6).</summary>
public class EntryPartsTests : ScreenContext
{
    [Fact]
    public void Totals_FixedOrder_TotalIsSubtotalLessDiscountPlusTax_DiscountRowOnlyWhenNotZero()
    {
        var totals = Render<QuroTotals>(p => p
            .Add(x => x.Subtotal, 1000m).Add(x => x.Discount, 100m).Add(x => x.Tax, 90m)
            .Add(x => x.CurrencyCode, "USD").Add(x => x.TestId, "t"));

        totals.FindAll("[data-testid]").Select(e => e.GetAttribute("data-testid"))
            .Should().Equal("t-subtotal", "t-discount", "t-tax", "t-total");
        totals.Find("[data-testid=t-discount] b").TextContent.Should().Be("-100.00");
        totals.Find("[data-testid=t-total] b").TextContent.Should().Be("990.00");
        totals.Find("[data-testid=t-total] small").TextContent.Should().Be("USD");

        var noDiscount = Render<QuroTotals>(p => p.Add(x => x.Subtotal, 5m).Add(x => x.Decimals, 0).Add(x => x.TestId, "t"));
        noDiscount.FindAll("[data-testid=t-discount]").Should().BeEmpty();
        noDiscount.Find("[data-testid=t-total] b").TextContent.Should().Be("5");
    }

    [Fact]
    public void Totals_BaseTotal_OnlyWhenCurrencyDiffers()
    {
        var foreign = Render<QuroTotals>(p => p.Add(x => x.Subtotal, 10m).Add(x => x.CurrencyCode, "USD")
            .Add(x => x.BaseTotal, 13500m).Add(x => x.BaseCurrencyCode, "KRW").Add(x => x.TestId, "t"));
        var local = Render<QuroTotals>(p => p.Add(x => x.Subtotal, 10m).Add(x => x.CurrencyCode, "KRW")
            .Add(x => x.BaseTotal, 10m).Add(x => x.BaseCurrencyCode, "KRW").Add(x => x.TestId, "t"));

        foreign.Find("[data-testid=t-base-total]").TextContent.Should().Contain("13,500").And.Contain("KRW");
        local.FindAll("[data-testid=t-base-total]").Should().BeEmpty();
    }

    [Theory]
    [InlineData(ChipKind.Neutral, "quro-chip-neutral")]
    [InlineData(ChipKind.Brand, "quro-chip-brand")]
    [InlineData(ChipKind.Warn, "quro-chip-warn")]
    [InlineData(ChipKind.Ok, "quro-chip-ok")]
    [InlineData(ChipKind.Danger, "quro-chip-danger")]
    public void StatusChip_KindClass_AndStatusCode(ChipKind kind, string css)
    {
        var chip = Render<QuroStatusChip>(p => p.Add(x => x.Code, "DR").Add(x => x.Kind, kind).Add(x => x.Text, "Draft"));

        chip.Find("span").ClassList.Should().Contain(["quro-chip", css]);
        chip.Find("span").GetAttribute("data-status").Should().Be("DR");
        chip.Find("span").TextContent.Should().Be("Draft");
    }

    // bUnit has no Blazor JS wrapping. A function that wraps its result itself is wrapped again, so calling dispose on it
    // throws when the frame goes, which ends the circuit. Only a browser shows the failure; this keeps the pattern out.
    [Fact]
    public void JsFunctions_ReturnPlainObjects_ForIJSObjectReferenceCallers()
    {
        var js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "QuroErp.Web", "wwwroot", "js", "quro.js"));

        js.Should().NotContain("DotNet.createJSObjectReference");
    }
}
