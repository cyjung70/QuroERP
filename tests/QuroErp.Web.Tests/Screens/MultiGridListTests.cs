using System.Globalization;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Common;
using QuroErp.Web.Components.Pages.Samples;
using QuroErp.Web.Components.Screens;

namespace QuroErp.Web.Tests.Screens;

/// <summary>
/// The list kind of the M screen (TASK-CORE-042, screen-templates.md 2) on the /samples/multi list example: status chips with the
/// server's counts, the row count, opening a row, new, Excel from the server with the search conditions, reset and the period.
/// </summary>
public class MultiGridListTests : ScreenContext
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private static DataGridPage<SampleDocument> Loaded(IRenderedComponent<SampleMulti> page, int rows = 10)
    {
        var grid = page.DataGrid<SampleDocument, SampleMulti>("multi-list-grid");
        page.WaitForAssertion(() => grid.Rows.Should().HaveCount(rows));
        return grid;
    }

    private static AngleSharp.Dom.IElement Chip(IRenderedComponent<SampleMulti> page, string status) =>
        page.Find($"[data-testid=multi-list-status-chip-{status}]");

    private static string ChipText(IRenderedComponent<SampleMulti> page, string status) =>
        string.Join(' ', Chip(page, status).TextContent.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static IRenderedComponent<QuroMultiGrid<SampleDocument>> List(IRenderedComponent<SampleMulti> page) =>
        page.FindComponent<QuroMultiGrid<SampleDocument>>();

    private IRenderedComponent<SampleMulti> RenderList()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/samples/multi?kind=list");
        return Render<SampleMulti>();
    }

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact, Trait("Id", "CORE-042-WT-01")]
    public void StatusChips_ShowAllAndEachStatusWithItsCount_AndAChipShowsOnlyItsRows()
    {
        var page = RenderList();
        var grid = Loaded(page);

        page.FindAll("[data-testid=multi-list-status-chip] button").Select(b => b.GetAttribute("data-status") ?? "")
            .Should().Equal("", "DR", "CF", "IP", "CL");
        ChipText(page, "all").Should().Be("전체 10");
        ChipText(page, "cf").Should().Be("확정 3");
        Chip(page, "all").GetAttribute("aria-pressed").Should().Be("true");
        page.Find("[data-testid=multi-list-count]").TextContent.Should().Contain("10건").And.Contain("더블클릭하면 문서가 열립니다");

        Chip(page, "cf").Click();

        grid.Rows.Should().HaveCount(3);
        grid.Column("statusName").Should().AllBe("확정");
        Chip(page, "cf").GetAttribute("aria-pressed").Should().Be("true");
        Chip(page, "all").GetAttribute("aria-pressed").Should().Be("false");
        page.Find("[data-testid=multi-list-count-rows]").TextContent.Should().Be("3건");
        ChipText(page, "all").Should().Be("전체 10", "the counts stay those of the search");

        Chip(page, "all").Click();

        grid.Rows.Should().HaveCount(10);
    }

    [Fact, Trait("Id", "CORE-042-WT-02")]
    public void StatusChips_ShowTheCountsTheApiGives_NotTheRowsOnTheScreen()
    {
        SampleDocument[] rows = [new() { Id = 1, DocNo = "D1", Status = "DR" }];
        var page = Render<QuroMultiGrid<SampleDocument>>(p => p
            .Add(x => x.Title, "list")
            .Add(x => x.TestId, "list")
            .Add(x => x.Definition, "samples.document.list")
            .Add(x => x.ReadOnly, true)
            .Add(x => x.LoadOnStart, true)
            .Add(x => x.StatusOf, d => d.Status)
            .Add(x => x.LoadList, () => Task.FromResult(new QuroListResult<SampleDocument>(rows, [new StatusCountDto("DR", 120), new StatusCountDto("CL", 5)]))));

        page.WaitForAssertion(() => page.Find("[data-testid=list-status-chip-dr]").TextContent.Should().Contain("120"));
        page.Find("[data-testid=list-status-chip-all]").TextContent.Should().Contain("125");
        page.Find("[data-testid=list-status-chip-cl]").TextContent.Should().Contain("CL", "without StatusText the chip shows the code");
        page.Find("[data-testid=list-count]").TextContent.Should().NotContain("더블클릭", "without OpenRow there is no open hint");
    }

    [Fact, Trait("Id", "CORE-042-WT-03")]
    public async Task DoubleClickOrEnter_OpensTheRowsDocumentScreen()
    {
        var page = RenderList();
        var grid = Loaded(page);
        JSInterop.VerifyInvoke("quroGridRowOpen");

        // Enter without a row under the focus opens the selected row
        grid.Select(0);
        await page.InvokeAsync(() => List(page).Instance.OnRowOpen(null));

        Uri.Should().EndWith("/samples/po-entry/PO261000010");

        // quro.js sends the row key of a double-clicked row
        Services.GetRequiredService<NavigationManager>().NavigateTo("/samples/multi?kind=list");
        grid = Loaded(page);
        await page.InvokeAsync(() => List(page).Instance.OnRowOpen(grid.KeyOf(2)));

        Uri.Should().EndWith("/samples/po-entry/PO261000008");
    }

    [Fact, Trait("Id", "CORE-042-WT-04")]
    public void New_OpensTheDocumentScreenEmpty_AndTheListHasNoSaveOrRowCommands()
    {
        var page = RenderList();
        Loaded(page);

        page.FindAll("[data-testid=multi-list-toolbar-save]").Should().BeEmpty();
        page.FindAll("[data-testid=multi-list-toolbar-add-row]").Should().BeEmpty();
        page.FindAll("[data-testid=multi-list-grid] [data-field=rowState]").Should().BeEmpty();

        page.Find("[data-testid=multi-list-toolbar-new]").Click();

        Uri.Should().EndWith("/samples/po-entry");
    }

    [Fact, Trait("Id", "CORE-042-WT-05")]
    public void Excel_AsksTheServerWithTheSearchedConditions_NotTheGridRows()
    {
        var page = RenderList();
        Loaded(page);
        page.Find("[data-testid=multi-list-search-customer]").Change("Cedar");
        page.Find("[data-testid=multi-list-search]").Submit();
        Loaded(page, 3);
        Chip(page, "ip").Click();
        // A condition changed after the search is not what the rows were read with
        page.Find("[data-testid=multi-list-search-customer]").Change("Delta");

        page.Find("[data-testid=multi-list-toolbar-export]").Click();

        Store.DocumentExports.Should().Equal(new SampleDocumentQuery(Today.AddDays(-30), Today, "Cedar"));
        JSInterop.VerifyInvoke("quroDownload").Arguments[0].Should().Be("sample-documents.xlsx");
    }

    [Fact, Trait("Id", "CORE-042-WT-06")]
    public void Period_HasAStartAndAnEndField_AndResetPutsTheDefaultsBack()
    {
        var page = RenderList();
        Loaded(page);
        var from = page.Find("[data-testid=multi-list-search-period-from]");
        page.Find("[data-testid=multi-list-search-period-to]").GetAttribute("value").Should().Be(Iso(Today));
        from.GetAttribute("value").Should().Be(Iso(Today.AddDays(-30)));

        page.Find("[data-testid=multi-list-search-period-from]").Change(Iso(Today.AddDays(-90)));
        page.Find("[data-testid=multi-list-search-customer]").Change("Delta");
        page.Find("[data-testid=multi-list-search]").Submit();
        Loaded(page, 3);

        page.Find("[data-testid=multi-list-search-reset]").Click();

        page.Find("[data-testid=multi-list-search-period-from]").GetAttribute("value").Should().Be(Iso(Today.AddDays(-30)));
        page.Find("[data-testid=multi-list-search-customer]").GetAttribute("value").Should().BeNullOrEmpty();
        page.Find("[data-testid=multi-list-search]").Submit();
        Loaded(page);
    }

    [Fact, Trait("Id", "CORE-042-WT-07")]
    public void WithoutTheListKind_TheEditableGridKeepsItsRowStatesAndBatchSave()
    {
        var page = Render<SampleMulti>();
        var items = page.DataGrid<SampleItem, SampleMulti>("multi-grid");
        page.WaitForAssertion(() => items.Rows.Should().HaveCount(2));
        page.FindAll("[data-testid=multi-list]").Should().BeEmpty();
        page.FindAll("[data-testid=multi-status-chip]").Should().BeEmpty("the editable grid has no status chips");
        page.FindAll("[data-testid=multi-count]").Should().BeEmpty();

        items.Edit(0, "name", "Apricot");
        items.Text(0, "rowState").Should().Be("수정");
        page.Find("[data-testid=multi-toolbar-save]").Click();

        page.WaitForAssertion(() => Store.Items().Select(i => i.Name).Should().Equal("Apricot", "Banana"));
    }

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
