using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Domain.Tests.Mm.Reports;

/// <summary>KR purchase VAT report rules (MM-BR-982). Base currency KRW (0 decimals), USD has 2.</summary>
public class VatPurchaseReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("KRW", 0), new Currency("USD", 2)]);

    private static VatPurchaseLine Line(
        long invoiceId, string kind, decimal supply, decimal tax, bool deductible = true, string type = "INV", long vendorId = 1,
        string vName = "ALPHA SUPPLY", long placeId = 1, decimal rate = 1m) =>
        new(invoiceId, type, placeId, placeId == 1 ? "HEAD OFFICE" : "BRANCH", placeId == 1 ? "1018204207" : "2208123459", vendorId,
            vName, vendorId == 1 ? "1234567891" : null, rate, kind, supply, tax, deductible);

    [Fact, Trait("Id", "MM-UT-982"), Trait("Id", "MM-UC-029-T01"), Trait("Rule", "MM-BR-982")]
    public void Build_SumsTaxableZeroRateAndExempt_PerBusinessPlace_WithATotal()
    {
        var result = VatPurchaseReport.Build(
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
        result.KindTotal.Should().Be(new VatPurchaseAmounts(380_000m, 30_000m, 30_000m, 0m));
        result.Kinds.First(k => k.BusinessPlaceName == "HEAD OFFICE").BusinessRegNo.Should().Be("1018204207");
    }

    [Fact, Trait("Id", "MM-UT-982"), Trait("Id", "MM-UC-029-T02"), Trait("Rule", "MM-BR-982")]
    public void Build_SplitsTheTax_IntoDeductibleAndNonDeductible_ByTheLine()
    {
        var result = VatPurchaseReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(1, TaxKind.VatStandard, 40_000m, 4_000m, deductible: false),
        ], "KRW", Rounder);

        result.Kinds.Single(k => k.TaxKind == TaxKind.VatStandard).Amounts
            .Should().Be(new VatPurchaseAmounts(140_000m, 14_000m, 10_000m, 4_000m));
    }

    [Theory, Trait("Id", "MM-UT-982"), Trait("Id", "MM-UC-029-T03"), Trait("Rule", "MM-BR-982")]
    [InlineData(-20_000), InlineData(20_000)]
    public void Build_CountsADebitMemoNegative_WhateverTheSignItWasStoredWith(int supply)
    {
        var result = VatPurchaseReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(2, TaxKind.VatStandard, supply, supply / 10m, type: "DM"),
        ], "KRW", Rounder);

        result.Kinds.Single(k => k.TaxKind == TaxKind.VatStandard).Amounts
            .Should().Be(new VatPurchaseAmounts(80_000m, 8_000m, 8_000m, 0m));
        result.Vendors.Single().Should().Match<VatPurchaseVendorRow>(v => v.InvoiceCount == 2 && v.SupplyAmt == 80_000m && v.TaxAmt == 8_000m);
    }

    [Fact, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    public void Build_GivesTheVendorTaxInvoices_TaxableAndZeroRateOnly_CountingDocuments()
    {
        var result = VatPurchaseReport.Build(
        [
            Line(1, TaxKind.VatStandard, 100_000m, 10_000m),
            Line(1, TaxKind.VatStandard, 20_000m, 2_000m),
            Line(2, TaxKind.VatZero, 50_000m, 0m),
            Line(3, TaxKind.VatExempt, 30_000m, 0m),
            Line(4, TaxKind.VatStandard, 10_000m, 1_000m, vendorId: 2, vName: "BETA PARTS"),
            Line(5, TaxKind.VatExempt, 7_000m, 0m, vendorId: 3, vName: "GAMMA FOODS"),
        ], "KRW", Rounder);

        result.Vendors.Select(v => (v.VName, v.BusinessRegNo, v.InvoiceCount, v.SupplyAmt, v.TaxAmt)).Should().Equal(
            ("ALPHA SUPPLY", "1234567891", 2, 170_000m, 12_000m),
            ("BETA PARTS", (string?)null, 1, 10_000m, 1_000m));
        (result.VendorInvoiceCount, result.VendorSupplyAmt, result.VendorTaxAmt).Should().Be((3, 180_000m, 13_000m));
    }

    [Fact, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    public void Build_ConvertsEachLine_ToTheBaseCurrency_WithItsDocumentRate()
    {
        var result = VatPurchaseReport.Build([Line(1, TaxKind.VatZero, 123.45m, 0m, rate: 1_380.5m)], "KRW", Rounder);

        // 123.45 × 1,380.5 = 170,422.725 → 170,423 (KRW 0 decimals)
        result.KindTotal.SupplyAmt.Should().Be(170_423m);
    }

    [Theory, Trait("Id", "MM-UT-982"), Trait("Rule", "MM-BR-982")]
    [InlineData(null, null, "2026-12-08", "2026-10-01", "2026-12-31")]
    [InlineData(null, null, "2026-02-14", "2026-01-01", "2026-03-31")]
    [InlineData("2026-04-10", null, "2026-12-08", "2026-04-10", "2026-06-30")]
    [InlineData(null, "2026-08-20", "2026-12-08", "2026-07-01", "2026-08-20")]
    [InlineData("2026-01-01", "2026-12-31", "2026-12-08", "2026-01-01", "2026-12-31")]
    public void Period_IsTheQuarterOfToday_AndAMissingEndTakesTheQuarterOfTheOther(
        string? from, string? to, string today, string expectedFrom, string expectedTo)
    {
        var period = VatPurchaseReport.Period(
            from is null ? null : DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture),
            to is null ? null : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        period.Should().Be((DateOnly.Parse(expectedFrom, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(expectedTo, System.Globalization.CultureInfo.InvariantCulture)));
    }
}
