using System.Globalization;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Bc;

namespace QuroErp.Web.Tests.Bc;

/// <summary>Item image shown inside other screens, with its large image window (BC-UC-022, TASK-BC-044).</summary>
public class ItemImageViewTests : BunitContext
{
    public ItemImageViewTests() => Services.AddWebLocalization();

    [Theory, Trait("Id", "BC-UC-022-T01"), Trait("Id", "MM-UT-820"), Trait("Rule", "MM-BR-820")]
    [InlineData("ko", "품목 이미지", "닫기")]
    [InlineData("en", "Item Image", "Close")]
    public void Click_OpensTheSameImageInTheLargeWindow_AndCloseHidesIt(string culture, string title, string close)
    {
        var image = RenderIn(culture);
        var small = image.Find("[data-testid=item-image] img").GetAttribute("src");
        small.Should().Be("/bc/item-image/A100?v=0");
        image.FindAll("[data-testid=item-image-window]").Should().BeEmpty();

        image.Find("[data-testid=item-image]").Click();

        image.Find("[data-testid=item-image-window] img").GetAttribute("src").Should().Be(small);
        image.Find("[data-testid=item-image-window] h2").TextContent.Should().Be(title);
        image.Find("[data-testid=item-image-window-item]").TextContent.Should().Be("A100 APPLE");
        image.Find("[data-testid=item-image-window-close]").TextContent.Should().Be(close);

        image.Find("[data-testid=item-image-window-close]").Click();
        image.FindAll("[data-testid=item-image-window]").Should().BeEmpty();
    }

    [Theory, Trait("Id", "BC-UC-022-T03"), Trait("Id", "MM-UT-820"), Trait("Rule", "MM-BR-820")]
    [InlineData("ko", "이미지가 없습니다.")]
    [InlineData("en", "No image.")]
    public void NotFound_ShowsTheDefaultImage_UntilAnotherItem(string culture, string message)
    {
        var image = RenderIn(culture);

        image.Find("img").TriggerEvent("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());

        image.Find("[data-testid=item-image-none]").TextContent.Trim().Should().Be(message);
        image.FindAll("img").Should().BeEmpty();
        image.FindAll("button").Should().BeEmpty();

        image.Render(p => p.Add(i => i.ItemCd, "B200"));
        image.Find("img").GetAttribute("src").Should().Be("/bc/item-image/B200?v=0");
    }

    private IRenderedComponent<ItemImage> RenderIn(string culture)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        return Render<ItemImage>(p => p.Add(i => i.ItemCd, "A100").Add(i => i.ItemName, "APPLE"));
    }
}
