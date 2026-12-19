using System.Globalization;
using Bunit;
using FluentAssertions;
using QuroErp.Contracts.Bc.Notices;
using QuroErp.Contracts.Common.Home;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages;

namespace QuroErp.Web.Tests.Common;

/// <summary>
/// The top of the home (TASK-CORE-120, app-shell.md 8): the drafts waiting for confirmation link to their review grids (0 grey and
/// not a link, a null count hidden), and the latest notices open the notice board, with their titles as plain text.
/// </summary>
public class HomePendingNoticeTests : BunitContext
{
    private static readonly HomeSummaryDto Summary = new(
        "KRW", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 19), null, null, null, null,
        new HomeStepCountsDto(null, null, null, null, null, null, null), new HomePendingConfirmDto(12, 0, 7, null));

    public HomePendingNoticeTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        Services.AddWebLocalization();
        Services.AddCompanyTime();
    }

    private IRenderedComponent<HomeBoard> RenderBoard(HomeSummaryDto? summary, IReadOnlyList<NoticeListItemDto>? notices = null) =>
        Render<HomeBoard>(p => p.Add(x => x.UserName, "Kim").Add(x => x.Summary, summary).Add(x => x.Notices, notices)
            .Add(x => x.TimeZone, TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul")));

    [Fact, Trait("Id", "CORE-120-UT-01"), Trait("Rule", "BC-BR-611")]
    public void Pending_ACountLinksToItsReviewGrid_ZeroIsGreyAndNotALink_NullIsHidden()
    {
        var home = RenderBoard(Summary);

        home.Find("[data-testid=home-pending] h2").TextContent.Should().Be("확정 대기");
        home.FindAll("[data-testid=home-pending] li").Select(li => li.GetAttribute("data-testid")).Should().Equal(
            "home-pending-sales-order", "home-pending-shipment", "home-pending-goods-receipt");
        var salesOrders = home.Find("[data-testid=home-pending-sales-order-count]");
        salesOrders.TagName.Should().Be("A");
        salesOrders.GetAttribute("href").Should().Be("/sd/sales-order-review");
        salesOrders.TextContent.Should().Be("12");
        home.Find("[data-testid=home-pending-goods-receipt-count]").GetAttribute("href").Should().Be("/mm/goods-receipt-review");
        var shipments = home.Find("[data-testid=home-pending-shipment-count]");
        shipments.TagName.Should().Be("SPAN");
        shipments.HasAttribute("href").Should().BeFalse();
        shipments.GetAttribute("aria-disabled").Should().Be("true");
        shipments.ClassList.Should().Contain("home-pending-zero");
        home.FindAll("[data-testid=home-pending-supplier-invoice]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-120-UT-02"), Trait("Rule", "BC-BR-611")]
    public void Pending_AllNullOrNoSummary_HidesTheArea()
    {
        var allNull = RenderBoard(Summary with { PendingConfirm = new HomePendingConfirmDto(null, null, null, null) });
        var noSummary = RenderBoard(null);

        allNull.FindAll("[data-testid=home-pending]").Should().BeEmpty();
        noSummary.FindAll("[data-testid=home-pending]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-120-UT-03"), Trait("Rule", "BC-BR-654")]
    public void Notices_ShowTheLatestFive_TitlesOpenTheNotice_AndTheAreaLinksToTheListAndANewNotice()
    {
        var at = new DateTimeOffset(2026, 12, 18, 16, 0, 0, TimeSpan.Zero);
        NoticeListItemDto[] notices =
        [
            new(9, "Holiday schedule", "Lee", at, 2, true),
            .. Enumerable.Range(1, 5).Select(i => new NoticeListItemDto(i, $"Notice {i}", "Kim", at, 0, false)),
        ];

        var home = RenderBoard(Summary, notices);

        home.Find("[data-testid=home-notice] h2").TextContent.Should().Be("공지사항");
        home.FindAll("[data-testid=home-notice-item]").Should().HaveCount(5);
        var first = home.Find("[data-testid=home-notice-title-9]");
        first.GetAttribute("href").Should().Be("/bc/notice/9");
        first.TextContent.Should().Be("Holiday schedule");
        // Written at 01:00 on the 19th in Seoul, the company time zone
        home.FindAll("[data-testid=home-notice-item]")[0].TextContent.Should().Contain("고정").And.Contain("Lee · 2026-12-19 · 댓글 2");
        home.Find("[data-testid=home-notice-all]").GetAttribute("href").Should().Be("/bc/notice");
        home.Find("[data-testid=home-notice-new]").GetAttribute("href").Should().Be("/bc/notice/new");
    }

    [Fact, Trait("Id", "CORE-120-UT-04"), Trait("Rule", "BC-BR-652")]
    public void Notices_NoneSaysSo_AndATitleWithMarkupIsShownAsText()
    {
        var empty = RenderBoard(Summary, []);
        var markup = RenderBoard(Summary, [new NoticeListItemDto(3, "<b>Bold</b><script>alert(1)</script>", "Kim", DateTimeOffset.UnixEpoch, 0, false)]);
        var unread = RenderBoard(Summary);

        empty.Find("[data-testid=home-notice-empty]").TextContent.Should().Be("공지사항이 없습니다.");
        var title = markup.Find("[data-testid=home-notice-title-3]");
        title.TextContent.Should().Be("<b>Bold</b><script>alert(1)</script>");
        title.QuerySelectorAll("b, script").Should().BeEmpty();
        unread.FindAll("[data-testid=home-notice]").Should().BeEmpty();
    }
}
