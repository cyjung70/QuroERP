using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.SalesOrders;

namespace QuroErp.Domain.Tests.Sd.SalesOrders;

/// <summary>Sales order closing rules (SD-UC-005, SD-BR-013, SD-BR-014).</summary>
public class SalesOrderClosingTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly SalesOrderClosingPeriod October = new(1, null, new(2026, 10, 31), At, "kim");
    private static readonly SalesOrderClosingPeriod November = new(2, new(2026, 11, 1), new(2026, 11, 30), At, "kim");

    [Fact, Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    public void Period_TheFirstMayHaveNoStart_AndLaterOnesStartTheDayAfterTheLastClosing()
    {
        var first = () => SalesOrderClosing.EnsurePeriod(null, new(2026, 10, 31), null);
        var firstWithStart = () => SalesOrderClosing.EnsurePeriod(new(2026, 10, 1), new(2026, 10, 31), null);
        var next = () => SalesOrderClosing.EnsurePeriod(new(2026, 12, 1), new(2026, 12, 31), November);
        var oneDay = () => SalesOrderClosing.EnsurePeriod(new(2026, 12, 1), new(2026, 12, 1), November);

        first.Should().NotThrow();
        firstWithStart.Should().NotThrow();
        next.Should().NotThrow();
        oneDay.Should().NotThrow();
    }

    [Theory, Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    [InlineData(null, "2026-12-31")]
    [InlineData("2026-11-15", "2026-12-31")]
    [InlineData("2026-12-02", "2026-12-31")]
    [InlineData("2026-12-01", "2026-11-30")]
    public void Period_ThatDoesNotFollowTheLastClosing_OrEndsBeforeItStarts_IsRejected(string? from, string close)
    {
        var fromDt = from is null ? (DateOnly?)null : DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture);
        var closeDt = DateOnly.Parse(close, System.Globalization.CultureInfo.InvariantCulture);

        var act = () => SalesOrderClosing.EnsurePeriod(fromDt, closeDt, November);

        var error = act.Should().Throw<DomainException>().Which;
        error.Code.Should().Be("SD-E-013");
        error.Args.Should().Equal(from ?? "", close, "2026-12-01");
    }

    [Fact, Trait("Id", "SD-UT-013"), Trait("Rule", "SD-BR-013")]
    public void FirstPeriod_EndingBeforeItStarts_IsRejected_WithoutAStartToShow()
    {
        var act = () => SalesOrderClosing.EnsurePeriod(new(2026, 10, 2), new(2026, 10, 1), null);

        act.Should().Throw<DomainException>().Which.Args.Should().Equal("2026-10-02", "2026-10-01", "");
    }

    [Fact, Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public void OnlyTheLastClosing_CanBeCancelled()
    {
        SalesOrderClosingPeriod[] closings = [October, November];

        SalesOrderClosing.Last(closings).Should().Be(November);
        SalesOrderClosing.NotLastArgs(November.Id, closings).Should().BeNull();
        SalesOrderClosing.NotLastArgs(October.Id, closings).Should().Equal("2026-11-30");
        SalesOrderClosing.Last([]).Should().BeNull();
    }

    [Fact, Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public void ReopenFrom_IsTheStart_OrTheDayAfterThePreviousClosing_WhenAStoredClosingHasNone()
    {
        var migrated = November with { FromDt = null };

        SalesOrderClosing.ReopenFrom(November, [October, November]).Should().Be(new DateOnly(2026, 11, 1));
        SalesOrderClosing.ReopenFrom(migrated, [October, migrated]).Should().Be(new DateOnly(2026, 11, 1));
        SalesOrderClosing.ReopenFrom(October, [October]).Should().BeNull();
    }

    [Fact, Trait("Id", "SD-UT-014"), Trait("Rule", "SD-BR-014")]
    public void ReopenedStatus_IsSoWithoutShipments_ReWithSome_AndClWhenNothingIsLeft()
    {
        SalesOrderClosing.ReopenedStatus([(10m, 0m), (5m, 0m)]).Should().Be("SO");
        SalesOrderClosing.ReopenedStatus([(10m, 4m), (5m, 0m)]).Should().Be("RE");
        SalesOrderClosing.ReopenedStatus([(10m, 10m), (5m, 5m)]).Should().Be("CL");
        SalesOrderClosing.ReopenedStatus([(0m, 0m)]).Should().Be("SO");
    }
}
