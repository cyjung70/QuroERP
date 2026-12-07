using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Web.Common;

namespace QuroErp.Web.Tests.Common;

/// <summary>The company date format the screens enter and show dates in (BC-BR-438, BC-BR-426).</summary>
public class CompanyDateFormatTests
{
    private static readonly DateOnly Day = new(2026, 12, 7);

    [Theory, Trait("Id", "BC-UT-438"), Trait("Rule", "BC-BR-438")]
    [InlineData("ko", "yyyy-MM-dd", "2026-12-07")]
    [InlineData("ko", "MM/dd/yyyy", "12/07/2026")]
    [InlineData("ko", "dd/MM/yyyy", "07/12/2026")]
    [InlineData("en", "yyyy-MM-dd", "2026-12-07")]
    [InlineData("en", "MM/dd/yyyy", "12/07/2026")]
    [InlineData("en", "dd/MM/yyyy", "07/12/2026")]
    public void Culture_ShowsDatesInTheCompanyFormat_WhateverTheLanguage(string lang, string dateFormat, string shown)
    {
        var culture = DisplayCulture.For(lang, dateFormat);

        DisplayCulture.FormatDate(Day, culture).Should().Be(shown);
        // Times keep the language's pattern
        culture.DateTimeFormat.ShortTimePattern.Should().Be(DisplayCulture.For(lang).DateTimeFormat.ShortTimePattern);
    }

    [Theory, Trait("Id", "BC-UT-426"), Trait("Rule", "BC-BR-426")]
    [InlineData(null)]
    [InlineData("yyyy/MM/dd")]
    public void Culture_WithoutAKnownFormat_UsesTheLanguagePattern(string? dateFormat) =>
        DisplayCulture.FormatDate(Day, DisplayCulture.For("en", dateFormat)).Should().Be("12/07/2026");

    [Fact, Trait("Id", "BC-UT-426"), Trait("Rule", "BC-BR-426")]
    public void CultureOf_ReadsTheScopeFormat_OrFallsBackToTheUserLanguage()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("ko");
        using var provider = new ServiceCollection().AddScoped<CompanyDateFormat>().BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<CompanyDateFormat>().Format = "dd/MM/yyyy";

        DisplayCulture.FormatDate(Day, CompanyDateFormat.CultureOf(scope.ServiceProvider)).Should().Be("07/12/2026");
        using var empty = new ServiceCollection().BuildServiceProvider();
        DisplayCulture.FormatDate(Day, CompanyDateFormat.CultureOf(empty)).Should().Be("2026-12-07");
    }
}
