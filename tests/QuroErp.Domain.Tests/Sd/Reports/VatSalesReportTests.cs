using System.Globalization;
using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>KR sales VAT report rules (SD-BR-983, SD-BR-984, SD-BR-134). Base currency KRW (0 decimals), USD has 2.</summary>
public class VatSalesReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("KRW", 0), new Currency("USD", 2)]);

    private static VatSalesLine Line(
        long invoiceId, string kind, decimal supply, decimal tax, string party = "BUSINESS", string type = "IV", long customerId = 1,
        string cName = "ALPHA TRADING", long placeId = 1, decimal rate = 1m, string? item = "WIDGET", string dnDt = "2026-10-05") =>
        new(invoiceId, type, $"{type}{invoiceId:D4}", DateOnly.Parse(dnDt, CultureInfo.InvariantCulture), placeId,
            placeId == 1 ? "HEAD OFFICE" : "BRANCH", placeId == 1 ? "1018204207" : "2208123459", customerId, cName, party,
            customerId == 1 ? "1234567891" : null, customerId == 1 ? "KIM" : null, rate, kind, item, supply, tax);

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T01"), Trait("Rule", "SD-BR-983")]
    public void Build_SumsTaxableZeroRateAndExempt_PerBusinessPlace_WithATotal()
    {
        var result = VatSalesReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(1, TaxKind.VatZero, 50_000m, 0m),
            Line(2, TaxKind.VatExempt, 30_000m, 0m),
            Line(3, TaxKind.VatStandard, 200_000m, 20_000m, placeId: 2),
            Line(4, TaxKind.None, 9_999m, 0m),
            Line(4, TaxKind.SalesTax, 9_999m, 999m),
        ], "KRW", Rounder);

        result.Kinds.Select(k => (k.BusinessPlaceName, k.TaxKind, k.Amounts.SupplyAmt, k.Amounts.TaxAmt)).Should().Equal(
            ("BRANCH", TaxKind.VatStandard, 200_000m, 20_000m),
            ("BRANCH", TaxKind.VatZero, 0m, 0m),
            ("BRANCH", TaxKind.VatExempt, 0m, 0m),
            ("HEAD OFFICE", TaxKind.VatStandard, 100_000m, 10_000m),
            ("HEAD OFFICE", TaxKind.VatZero, 50_000m, 0m),
            ("HEAD OFFICE", TaxKind.VatExempt, 30_000m, 0m));
        result.KindTotal.Should().Be(new VatSalesAmounts(380_000m, 30_000m, 380_000m, 30_000m, 0m, 0m));
        result.Kinds.First(k => k.BusinessPlaceName == "HEAD OFFICE").BusinessRegNo.Should().Be("1018204207");
    }

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T01"), Trait("Rule", "SD-BR-983")]
    public void Build_SplitsEachKind_IntoBusinessesAndIndividuals_ByTheCustomersPartyType()
    {
        var result = VatSalesReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(2, TaxKind.VatStandard, 40_000m, 4_000m, party: "INDIVIDUAL", customerId: 2, cName: "HONG GILDONG"),
            Line(3, TaxKind.VatExempt, 7_000m, 0m, party: "INDIVIDUAL", customerId: 2, cName: "HONG GILDONG"),
            Line(4, TaxKind.VatStandard, 10_000m, 1_000m, party: null!, customerId: 3, cName: "NO PARTY"),
        ], "KRW", Rounder);

        result.Kinds.Single(k => k.TaxKind == TaxKind.VatStandard).Amounts
            .Should().Be(new VatSalesAmounts(150_000m, 15_000m, 100_000m, 10_000m, 50_000m, 5_000m));
        result.Kinds.Single(k => k.TaxKind == TaxKind.VatExempt).Amounts
            .Should().Be(new VatSalesAmounts(7_000m, 0m, 0m, 0m, 7_000m, 0m));
    }

    [Theory, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UC-050-T02"), Trait("Rule", "SD-BR-983")]
    [InlineData(-20_000), InlineData(20_000)]
    public void Build_CountsACreditMemoNegative_WhateverTheSignItWasStoredWith(int supply)
    {
        var result = VatSalesReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(2, TaxKind.VatStandard, supply, supply / 10m, type: "CM", dnDt: "2026-10-20"),
        ], "KRW", Rounder);

        result.Kinds.Single(k => k.TaxKind == TaxKind.VatStandard).Amounts
            .Should().Be(new VatSalesAmounts(80_000m, 8_000m, 80_000m, 8_000m, 0m, 0m));
        result.Customers.Single().Should().Match<VatSalesCustomerRow>(c => c.InvoiceCount == 2 && c.SupplyAmt == 80_000m && c.TaxAmt == 8_000m);
        result.TaxInvoices.Select(t => (t.DnNo, t.SupplyAmt, t.TaxAmt)).Should().Equal(("IV0001", 100_000m, 10_000m), ("CM0002", -20_000m, -2_000m));
    }

    [Fact, Trait("Id", "SD-UT-983"), Trait("Id", "SD-UT-134"), Trait("Id", "SD-UC-050-T04"), Trait("Rule", "SD-BR-983"), Trait("Rule", "SD-BR-134")]
    public void Build_GivesTheCustomerTaxInvoices_BusinessesTaxableAndZeroRateOnly_CountingDocuments()
    {
        var result = VatSalesReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(1, TaxKind.VatStandard, 20_000m, 2_000m),
            Line(2, TaxKind.VatZero, 50_000m, 0m),
            Line(3, TaxKind.VatExempt, 30_000m, 0m),
            Line(4, TaxKind.VatStandard, 10_000m, 1_000m, customerId: 2, cName: "BETA EXPORT"),
            Line(5, TaxKind.VatStandard, 40_000m, 4_000m, party: "INDIVIDUAL", customerId: 3, cName: "HONG GILDONG"),
        ], "KRW", Rounder);

        result.Customers.Select(c => (c.CName, c.BusinessRegNo, c.InvoiceCount, c.SupplyAmt, c.TaxAmt)).Should().Equal(
            ("ALPHA TRADING", "1234567891", 2, 170_000m, 12_000m),
            ("BETA EXPORT", (string?)null, 1, 10_000m, 1_000m));
        (result.CustomerInvoiceCount, result.CustomerSupplyAmt, result.CustomerTaxAmt).Should().Be((3, 180_000m, 13_000m));
        result.TaxInvoices.Select(t => t.CName).Should().NotContain("HONG GILDONG");
    }

    [Fact, Trait("Id", "SD-UT-984"), Trait("Id", "SD-UC-050-T03"), Trait("Rule", "SD-BR-984")]
    public void Build_GivesATaxInvoicePerDocument_InDateOrder_WithTheCustomerAndTheItemSummary()
    {
        var result = VatSalesReport.Build(
        [
            Line(7, TaxKind.VatStandard, 10_000m, 1_000m, item: "PUMP", dnDt: "2026-11-02"),
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m, item: "WIDGET A"),
            Line(1, TaxKind.VatZero, 50_000m, 0m, item: "WIDGET B"),
            Line(1, TaxKind.VatStandard, 20_000m, 2_000m, item: "WIDGET C"),
            Line(1, TaxKind.VatExempt, 30_000m, 0m, item: "BOOK"),
        ], "KRW", Rounder);

        result.TaxInvoices.Select(t => (t.DnDt, t.DnNo, t.BusinessRegNo, t.CName, t.CeoName, t.SupplyAmt, t.TaxAmt, t.ItemName, t.OtherItemCount))
            .Should().Equal(
                (new DateOnly(2026, 10, 5), "IV0001", "1234567891", "ALPHA TRADING", "KIM", 170_000m, 12_000m, "WIDGET A", 2),
                (new DateOnly(2026, 11, 2), "IV0007", "1234567891", "ALPHA TRADING", "KIM", 10_000m, 1_000m, "PUMP", 0));
    }

    [Fact, Trait("Id", "SD-UT-983"), Trait("Rule", "SD-BR-983")]
    public void Build_ConvertsEachLine_ToTheBaseCurrency_WithItsDocumentRate()
    {
        var result = VatSalesReport.Build([Line(1, TaxKind.VatZero, 123.45m, 0m, rate: 1_380.5m)], "KRW", Rounder);

        // 123.45 × 1,380.5 = 170,422.725 → 170,423 (KRW 0 decimals)
        result.KindTotal.SupplyAmt.Should().Be(170_423m);
        result.TaxInvoices.Single().SupplyAmt.Should().Be(170_423m);
    }

    [Theory, Trait("Id", "SD-UT-983"), Trait("Rule", "SD-BR-983")]
    [InlineData(null, null, "2026-12-08", "2026-10-01", "2026-12-31")]
    [InlineData(null, null, "2026-02-14", "2026-01-01", "2026-03-31")]
    [InlineData("2026-04-10", null, "2026-12-08", "2026-04-10", "2026-06-30")]
    [InlineData(null, "2026-08-20", "2026-12-08", "2026-07-01", "2026-08-20")]
    [InlineData("2026-01-01", "2026-12-31", "2026-12-08", "2026-01-01", "2026-12-31")]
    public void Period_IsTheQuarterOfToday_AndAMissingEndTakesTheQuarterOfTheOther(
        string? from, string? to, string today, string expectedFrom, string expectedTo)
    {
        var period = VatSalesReport.Period(
            from is null ? null : DateOnly.Parse(from, CultureInfo.InvariantCulture),
            to is null ? null : DateOnly.Parse(to, CultureInfo.InvariantCulture),
            DateOnly.Parse(today, CultureInfo.InvariantCulture));

        period.Should().Be((DateOnly.Parse(expectedFrom, CultureInfo.InvariantCulture), DateOnly.Parse(expectedTo, CultureInfo.InvariantCulture)));
    }
}
