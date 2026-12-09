using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>
/// Period sales report rules (SD-BR-951, SD-BR-965, SD-BR-966, SD-BR-970, SD-BR-981), one test or more per row basis. Base currency
/// USD (2 decimals). The documents of 2026:
/// D1 invoice ALPHA (US, CA), rep KIM, 15 Jan, 300: BOLT 200, NUT 100.
/// D2 Credit Memo ALPHA, no rep, 3 Mar, −50: BOLT −50.
/// D3 invoice BETA (KR, no state), rep LEE, 20 Mar, 10,000 JPY at 0.0067 = 67.00: NUT 3,333, a line without class 6,667.
/// D4 invoice BETA, rep LEE, 31 Dec, 100: PIN, BOLT and NUT 1 each (33.33 each, the rest 0.01 on the first).
/// D5 invoice ALPHA, rep empty, 10 Feb, stored before the supply amount (supply 0, total 40), no lines.
/// </summary>
public class PeriodSalesReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("JPY", 0)]);

    private static readonly PeriodSalesDocument[] Documents =
    [
        Doc(1, 10, "ALPHA", "US", "CA", "KIM", "IV", new(2026, 1, 15), 300m),
        Doc(2, 10, "ALPHA", "US", "CA", null, "CM", new(2026, 3, 3), -50m),
        Doc(3, 20, "BETA", "KR", null, "LEE", "IV", new(2026, 3, 20), 10_000m, currency: "JPY", rate: 0.0067m),
        Doc(4, 20, "BETA", "KR", " ", "LEE", "IV", new(2026, 12, 31), 100m),
        new(5, 10, "ALPHA", "US", "CA", "", "IV", new(2026, 2, 10), 0m, 40m, "USD", 1m),
    ];

    private static readonly PeriodSalesLine[] Lines =
    [
        new(1, 1, "BOLT", 200m, 200m), new(2, 1, "NUT", 100m, 100m),
        new(3, 2, "BOLT", -50m, -50m),
        new(4, 3, "NUT", 3_333m, 3_333m), new(5, 3, null, 6_667m, 6_667m),
        new(6, 4, "PIN", 1m, 1m), new(7, 4, "BOLT", 1m, 1m), new(8, 4, "NUT", 1m, 1m),
    ];

    private static IReadOnlyList<PeriodSalesRow> Rows(PeriodSalesGrouping grouping) =>
        PeriodSalesReport.Summarize(grouping, Documents, Lines, "USD", Rounder);

    [Fact, Trait("Id", "SD-UT-965"), Trait("Id", "SD-UC-019-T02")]
    public void TheYear_IsThisYearByDefault_AndTheListIsThisYearTo9YearsBefore_NewestFirst()
    {
        var today = new DateOnly(2026, 12, 9);

        PeriodSalesReport.YearOf(null, today).Should().Be(2026);
        PeriodSalesReport.YearOf(2020, today).Should().Be(2020);
        PeriodSalesReport.Years(today).Should().Equal(2026, 2025, 2024, 2023, 2022, 2021, 2020, 2019, 2018, 2017);
        PeriodSalesReport.Period(2026).Should().Be((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Id", "SD-UC-019-T01"), Trait("Rule", "SD-BR-966")]
    public void ByClass_SplitsEachDocumentOverItsLines_ByMonth_AndTheRoundingRestGoesToTheLargestLine()
    {
        var rows = Rows(PeriodSalesGrouping.Class);

        rows.Select(r => (r.Key.Class, r.SalesAmt, r.CreditAmt, r.NetAmt)).Should().Equal(
            (null, 84.67m, 0m, 84.67m), ("BOLT", 233.33m, 50m, 183.33m), ("NUT", 155.66m, 0m, 155.66m), ("PIN", 33.34m, 0m, 33.34m));
        var bolt = rows[1];
        bolt.MonthSales[0].Should().Be(200m);
        bolt.MonthSales[11].Should().Be(33.33m);
        bolt.MonthCredit[2].Should().Be(50m);
        rows[0].MonthSales[1].Should().Be(40m);
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Id", "SD-UC-019-T01"), Trait("Rule", "SD-BR-966")]
    public void ByCustomerRegionClass_GroupsByCustomerByNameThenRegionThenClass()
    {
        Rows(PeriodSalesGrouping.CustomerRegionClass).Select(r => (r.Key.CustomerName, r.Key.Country, r.Key.State, r.Key.Class, r.NetAmt))
            .Should().Equal(
                ("ALPHA", "US", "CA", null, 40m), ("ALPHA", "US", "CA", "BOLT", 150m), ("ALPHA", "US", "CA", "NUT", 100m),
                ("BETA", "KR", null, null, 44.67m), ("BETA", "KR", null, "BOLT", 33.33m), ("BETA", "KR", null, "NUT", 55.66m),
                ("BETA", "KR", null, "PIN", 33.34m));
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-966")]
    public void ByRegionClass_GroupsByRegionThenClass()
    {
        Rows(PeriodSalesGrouping.RegionClass).Select(r => (r.Key.Country, r.Key.State, r.Key.Class, r.NetAmt)).Should().Equal(
            ("KR", null, null, 44.67m), ("KR", null, "BOLT", 33.33m), ("KR", null, "NUT", 55.66m), ("KR", null, "PIN", 33.34m),
            ("US", "CA", null, 40m), ("US", "CA", "BOLT", 150m), ("US", "CA", "NUT", 100m));
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-966")]
    public void ByClassRegion_GroupsByClassThenRegion()
    {
        Rows(PeriodSalesGrouping.ClassRegion).Select(r => (r.Key.Class, r.Key.Country, r.NetAmt)).Should().Equal(
            (null, "KR", 44.67m), (null, "US", 40m), ("BOLT", "KR", 33.33m), ("BOLT", "US", 150m), ("NUT", "KR", 55.66m),
            ("NUT", "US", 100m), ("PIN", "KR", 33.34m));
    }

    [Fact, Trait("Id", "SD-UT-966"), Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-981")]
    public void ByCustomer_CountsDocumentTotals_InTheBaseCurrency_AndAnOldDocumentItsTotal()
    {
        Rows(PeriodSalesGrouping.Customer).Select(r => (r.Key.CustomerId, r.Key.CustomerName, r.Key.Class, r.SalesAmt, r.CreditAmt))
            .Should().Equal((10L, "ALPHA", null, 340m, 50m), (20L, "BETA", null, 167m, 0m));
    }

    [Fact, Trait("Id", "SD-UT-951"), Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-951")]
    public void ByRegion_IsTheCustomersCountryAndState_AnEmptyStateIsTheCountryAlone()
    {
        Rows(PeriodSalesGrouping.Region).Select(r => (r.Key.Country, r.Key.State, r.SalesAmt, r.CreditAmt))
            .Should().Equal(("KR", null, 167m, 0m), ("US", "CA", 340m, 50m));
    }

    [Fact, Trait("Id", "SD-UT-951"), Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-951")]
    public void ByRep_IsTheDocumentsRep_AndDocumentsWithoutOneAreOneRow()
    {
        Rows(PeriodSalesGrouping.Rep).Select(r => (r.Key.Rep, r.SalesAmt, r.CreditAmt, r.NetAmt))
            .Should().Equal((null, 40m, 50m, -10m), ("KIM", 300m, 0m, 300m), ("LEE", 167m, 0m, 167m));
    }

    [Fact, Trait("Id", "SD-UT-970"), Trait("Id", "SD-UT-966"), Trait("Rule", "SD-BR-970")]
    public void EveryRowBasis_HasTheSameTotals_MonthByMonth()
    {
        var totals = Enum.GetValues<PeriodSalesGrouping>().Select(g => PeriodSalesReport.Total(Rows(g))).ToList();

        totals.Should().AllSatisfy(t =>
        {
            t.SalesAmt.Should().Be(507m);
            t.CreditAmt.Should().Be(50m);
            t.NetAmt.Should().Be(457m);
            t.MonthSales.Should().Equal(totals[0].MonthSales);
            t.MonthCredit.Should().Equal(totals[0].MonthCredit);
        });
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Rule", "SD-BR-965")]
    public void TheTotalRow_IsTheSumOfTheRows_AndNoDocumentsGiveNoRows()
    {
        var total = PeriodSalesReport.Total(Rows(PeriodSalesGrouping.Customer));

        total.MonthSales.Should().Equal(300m, 40m, 67m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 100m);
        total.MonthCredit.Should().Equal(0m, 0m, 50m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m, 0m);
        PeriodSalesReport.Summarize(PeriodSalesGrouping.Class, [], [], "USD", Rounder).Should().BeEmpty();
    }

    private static PeriodSalesDocument Doc(
        long id, long customerId, string name, string? country, string? state, string? rep, string type, DateOnly dnDt, decimal supply,
        string currency = "USD", decimal rate = 1m) =>
        new(id, customerId, name, country, state, rep, type, dnDt, supply, supply, currency, rate);
}
