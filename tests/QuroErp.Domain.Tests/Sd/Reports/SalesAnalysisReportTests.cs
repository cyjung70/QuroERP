using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>
/// Sales analysis rules (SD-BR-951 to SD-BR-959, SD-BR-965, SD-BR-966, SD-BR-970, SD-BR-981). Base currency USD (2 decimals),
/// JPY has 0.
/// </summary>
public class SalesAnalysisReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("JPY", 0)]);
    private static readonly DateOnly Today = new(2026, 11, 5);

    // ALPHA: invoice IV-1 (2 lines, rep KIM) and Credit Memo CM-1; BETA: a JPY invoice without a rep and an invoice of rep LEE
    private static readonly SalesLine[] Lines =
    [
        Line(1, 11, "IV", "IV-1", new(2026, 1, 10), 10, "ALPHA", "KIM", 100, "BOLT", "HW", qty: 10, price: 10m, amount: 100m),
        Line(1, 12, "IV", "IV-1", new(2026, 1, 10), 10, "ALPHA", "KIM", 200, "NUT", "HW", qty: 5, price: 4m, amount: 20m),
        Line(2, 21, "CM", "CM-1", new(2026, 2, 3), 10, "ALPHA", "KIM", 100, "BOLT", "HW", qty: -2, price: 10m, amount: -20m),
        // 3 × 1,000 JPY at 0.0067 = 20.10 USD
        Line(3, 31, "IV", "IV-2", new(2026, 1, 20), 20, "BETA", null, 300, "GLUE", null, qty: 3, price: 1000m, amount: 3000m, currency: "JPY",
            rate: 0.0067m),
        // VAT-included: the supply amount counts, not the amount
        Line(4, 41, "IV", "IV-3", new(2026, 2, 1), 20, "BETA", "LEE", 400, "TAPE", "PK", qty: 1, price: 11m, amount: 11m, supply: 10m),
    ];

    [Fact, Trait("Id", "SD-UC-011-T02"), Trait("Id", "SD-UC-012-T02"), Trait("Id", "SD-UC-013-T02"), Trait("Id", "SD-UC-017-T02")]
    public void Period_WithoutDates_IsTheViewsDefault()
    {
        SalesAnalysisReport.Period(SalesAnalysisView.Customer, null, null, null, Today).Should().Be((Today, Today));
        SalesAnalysisReport.Period(SalesAnalysisView.Rep, null, null, null, Today).Should().Be((Today, Today));
        SalesAnalysisReport.Period(SalesAnalysisView.Item, null, null, null, Today).Should().Be((Today.AddDays(-7), Today));
        SalesAnalysisReport.Period(SalesAnalysisView.Item2, null, null, null, Today).Should().Be((Today.AddDays(-7), Today));
        SalesAnalysisReport.Period(SalesAnalysisView.ItemCustomer, null, null, null, Today).Should().Be((Today.AddDays(-7), Today));
        SalesAnalysisReport.Period(SalesAnalysisView.CustomerDetail, null, null, null, Today).Should().Be((Today.AddDays(-120), Today));
        SalesAnalysisReport.Period(SalesAnalysisView.ItemDetail, null, null, null, Today).Should().Be((Today.AddDays(-120), Today));
        SalesAnalysisReport.Period(SalesAnalysisView.RepDetail, null, new DateOnly(2026, 10, 31), null, Today)
            .Should().Be((new DateOnly(2026, 7, 3), new DateOnly(2026, 10, 31)));
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Id", "SD-UC-022-T02")]
    public void Period_OfTheClassView_IsAYear_ThisYearByDefault_AndAtMost9YearsBack()
    {
        SalesAnalysisReport.Period(SalesAnalysisView.Class, null, null, null, Today).Should().Be((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        SalesAnalysisReport.Period(SalesAnalysisView.Class, null, null, 2017, Today).Should().Be((new DateOnly(2017, 1, 1), new DateOnly(2017, 12, 31)));
        SalesAnalysisReport.Period(SalesAnalysisView.Class, null, null, 2016, Today).Should().Be((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "SD-UT-952"), Trait("Id", "SD-UT-981"), Trait("Id", "SD-UC-011-T01")]
    public void ByCustomer_GivesEachCustomerAndDocumentType_TheSupplyAmountInTheBaseCurrency_AndTheCustomersRep()
    {
        var rows = SalesAnalysisReport.ByCustomer(Lines, "USD", Rounder);

        rows.Select(r => (r.CustomerName, r.Type, r.Amount, r.Rep)).Should().Equal(
            ("ALPHA", "IV", 120m, "ALPHA-C"), ("ALPHA", "CM", -20m, "ALPHA-C"), ("BETA", "IV", 30.10m, "BETA-C"));
    }

    [Fact, Trait("Id", "SD-UT-953"), Trait("Id", "SD-UC-012-T01")]
    public void CustomerDetail_GivesEachDocument_WithTheCustomersRunningTotal_ByDateAndNumber()
    {
        var rows = SalesAnalysisReport.CustomerDetail(Lines, "USD", Rounder);

        rows.Select(r => (r.CustomerName, r.DnNo, r.Type, r.Amount, r.RunningAmt)).Should().Equal(
            ("ALPHA", "IV-1", "IV", 120m, 120m), ("ALPHA", "CM-1", "CM", -20m, 100m),
            ("BETA", "IV-2", "IV", 20.10m, 20.10m), ("BETA", "IV-3", "IV", 10m, 30.10m));
    }

    [Fact, Trait("Id", "SD-UT-956"), Trait("Id", "SD-UC-013-T01")]
    public void ByItemClass_GivesTheOrderAndNetSales_AndTheDifference_PerClass()
    {
        var orders = new[]
        {
            new SalesOrderClassLine("HW", 20m, 200m, 200m, "USD", 1m),
            new SalesOrderClassLine("ZZ", 1m, 5m, 0m, "USD", 1m),
        };

        var rows = SalesAnalysisReport.ByItemClass(orders, Lines, "USD", Rounder);

        rows.Select(r => (r.ItemClass, r.SoQty, r.SoAmt, r.SalesQty, r.SalesAmt, r.DiffQty, r.DiffAmt)).Should().Equal(
            (null, 0m, 0m, 3m, 20.10m, -3m, -20.10m),
            ("HW", 20m, 200m, 13m, 100m, 7m, 100m),
            ("PK", 0m, 0m, 1m, 10m, -1m, -10m),
            ("ZZ", 1m, 5m, 0m, 0m, 1m, 5m));
    }

    [Fact, Trait("Id", "SD-UT-957"), Trait("Id", "SD-UC-014-T01")]
    public void ByItem_GivesEveryItemOfTheFilter_WithStockAndNetSales_ByClassAndCode()
    {
        var items = new[]
        {
            new SalesItem(200, "NUT", "Nut", "HW", "Y", 7m),
            new SalesItem(100, "BOLT", "Bolt", "HW", "N", 3m),
            new SalesItem(500, "WASHER", "Washer", "HW", null, 0m),
        };

        var rows = SalesAnalysisReport.ByItem(items, Lines, "USD", Rounder);

        rows.Select(r => (r.ItemCd, r.Inactive, r.OnhandQty, r.SalesQty, r.SalesAmt)).Should().Equal(
            ("BOLT", true, 3m, 8m, 80m), ("NUT", false, 7m, 5m, 20m), ("WASHER", false, 0m, 0m, 0m));
    }

    [Fact, Trait("Id", "SD-UT-958"), Trait("Id", "SD-UC-015-T01")]
    public void ItemCustomer_GivesEverySalesLine_ByClassItemDateAndNumber()
    {
        var rows = SalesAnalysisReport.ItemCustomer(Lines, "USD", Rounder);

        rows.Select(r => (r.ItemClass, r.ItemCd, r.DnNo, r.CustomerName, r.Qty, r.Amount)).Should().Equal(
            (null, "GLUE", "IV-2", "BETA", 3m, 20.10m),
            ("HW", "BOLT", "IV-1", "ALPHA", 10m, 100m),
            ("HW", "BOLT", "CM-1", "ALPHA", -2m, -20m),
            ("HW", "NUT", "IV-1", "ALPHA", 5m, 20m),
            ("PK", "TAPE", "IV-3", "BETA", 1m, 10m));
    }

    [Fact, Trait("Id", "SD-UT-959"), Trait("Id", "SD-UC-016-T01")]
    public void ItemDetail_GivesTheLines_ByDateAndNumber_WithTheDocumentsPrice()
    {
        var rows = SalesAnalysisReport.ItemDetail(Lines.Where(l => l.ItemId is 100 or 300), "USD", Rounder);

        rows.Select(r => (r.DnNo, r.CustomerName, r.Qty, r.Price, r.CurrencyCode, r.Amount)).Should().Equal(
            ("IV-1", "ALPHA", 10m, 10m, "USD", 100m),
            ("IV-2", "BETA", 3m, 1000m, "JPY", 20.10m),
            ("CM-1", "ALPHA", -2m, 10m, "USD", -20m));
    }

    [Fact, Trait("Id", "SD-UT-954"), Trait("Id", "SD-UT-951"), Trait("Id", "SD-UC-017-T01")]
    public void ByRep_UsesTheInvoicesRep_AndPutsInvoicesWithoutOneInOneRowLast()
    {
        var rows = SalesAnalysisReport.ByRep(Lines, "USD", Rounder);

        rows.Select(r => (r.Rep, r.Amount)).Should().Equal(("KIM", 100m), ("LEE", 10m), (null, 20.10m));
    }

    [Fact, Trait("Id", "SD-UT-955"), Trait("Id", "SD-UC-018-T01")]
    public void RepDetail_GivesTheDocuments_ByRepCustomerAndNumber_WithASubtotalPerRep()
    {
        var rows = SalesAnalysisReport.RepDetail(Lines, "USD", Rounder);

        rows.Select(r => (r.Rep, r.DnNo, r.Amount, r.Subtotal)).Should().Equal(
            ("KIM", "CM-1", -20m, false), ("KIM", "IV-1", 120m, false), ("KIM", null, 100m, true),
            ("LEE", "IV-3", 10m, false), ("LEE", null, 10m, true),
            (null, "IV-2", 20.10m, false), (null, null, 20.10m, true));
    }

    [Fact, Trait("Id", "SD-UT-965"), Trait("Id", "SD-UT-966"), Trait("Id", "SD-UC-022-T01")]
    public void ByClassYear_GivesEachMonthsSalesAndCredit_AndTheYearsNetSales()
    {
        var rows = SalesAnalysisReport.ByClassYear(Lines, "USD", Rounder);

        rows.Select(r => r.ItemClass).Should().Equal(null, "HW", "PK");
        var hw = rows[1];
        hw.Sales[0].Should().Be(120m);
        hw.Credit[1].Should().Be(20m);
        (hw.TotalSales, hw.TotalCredit, hw.TotalActual).Should().Be((120m, 20m, 100m));
        rows[2].Sales[1].Should().Be(10m);
        rows.Sum(r => r.TotalActual).Should().Be(130.10m);
    }

    [Fact, Trait("Id", "SD-UT-970")]
    public void EveryView_HasTheSameNetTotal()
    {
        const decimal Net = 130.10m;

        SalesAnalysisReport.ByCustomer(Lines, "USD", Rounder).Sum(r => r.Amount).Should().Be(Net);
        SalesAnalysisReport.ByRep(Lines, "USD", Rounder).Sum(r => r.Amount).Should().Be(Net);
        SalesAnalysisReport.ByItemClass([], Lines, "USD", Rounder).Sum(r => r.SalesAmt).Should().Be(Net);
        SalesAnalysisReport.ItemCustomer(Lines, "USD", Rounder).Sum(r => r.Amount).Should().Be(Net);
        SalesAnalysisReport.CustomerDetail(Lines, "USD", Rounder).Sum(r => r.Amount).Should().Be(Net);
        SalesAnalysisReport.RepDetail(Lines, "USD", Rounder).Where(r => !r.Subtotal).Sum(r => r.Amount).Should().Be(Net);
        SalesAnalysisReport.ByClassYear(Lines, "USD", Rounder).Sum(r => r.TotalActual).Should().Be(Net);
    }

    [Fact, Trait("Id", "SD-UT-981")]
    public void ALineStoredBeforeTheSupplyAmount_CountsItsAmount()
    {
        var line = Line(9, 91, "IV", "IV-9", Today, 10, "ALPHA", null, 100, "BOLT", "HW", qty: 1, price: 5m, amount: 5m, supply: 0m);

        SalesAnalysisReport.BaseAmount(line, "USD", Rounder).Should().Be(5m);
    }

    private static SalesLine Line(
        long invoiceId, long lineId, string type, string dnNo, DateOnly dnDt, long customerId, string customer, string? rep, long itemId,
        string itemCd, string? itemClass, decimal qty, decimal price, decimal amount, decimal? supply = null, string currency = "USD",
        decimal rate = 1m) =>
        new(invoiceId, lineId, type, dnNo, dnDt, customerId, customer, customer + "-C", rep, itemId, itemCd, itemCd.ToLowerInvariant(), itemClass,
            qty, price, amount, supply ?? amount, currency, rate);
}
