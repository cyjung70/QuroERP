using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Domain.Tests.Sd.Reports;

/// <summary>US Sales Tax report rules (SD-BR-982, SD-BR-981). Base currency USD (2 decimals).</summary>
public class SalesTaxReportTests
{
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("CAD", 2)]);
    private static readonly DateOnly Today = new(2026, 12, 10);

    // Tax areas: 1 CA-LA (CA), 2 CA-SF (CA), 3 NY-NYC (NY)
    [Fact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T01"), Trait("Rule", "SD-BR-982")]
    public void Build_SumsTaxableExemptAndTax_PerStateTaxAreaAndCertificate_InvoicesPlusCreditMemosMinus()
    {
        var lines = new[]
        {
            Taxable(1, "IV", 1, 100m, 9.5m),
            Taxable(1, "IV", 1, 50m, 4.75m),
            // A Credit Memo stored negative lowers the area
            Taxable(2, "CM", 1, -20m, -1.9m),
            Taxable(3, "IV", 2, 200m, 17.25m),
            Taxable(4, "IV", 3, 300m, 26.63m),
            // Exempt sales of CA by certificate: R-100 twice, R-200 once and a Credit Memo stored positive still counts negative
            Exempt(5, "IV", "CA", "R-100", 400m),
            Exempt(6, "IV", "CA", "R-100", 100m),
            Exempt(7, "IV", "CA", "R-200", 70m),
            Exempt(8, "CM", "CA", "R-200", 30m),
        };

        var rows = SalesTaxReport.Build(lines, null, null, "USD", Rounder);

        rows.Select(r => (r.StateCode, r.TaxAreaCode, r.TaxExemptionCertNo, r.TaxableAmt, r.ExemptAmt, r.TaxAmt)).Should().Equal(
            ("CA", null, "R-100", 0m, 500m, 0m),
            ("CA", null, "R-200", 0m, 40m, 0m),
            ("CA", "CA-LA", null, 130m, 0m, 12.35m),
            ("CA", "CA-SF", null, 200m, 0m, 17.25m),
            ("NY", "NY-NYC", null, 300m, 0m, 26.63m));
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Id", "SD-UC-049-T03"), Trait("Rule", "SD-BR-982")]
    public void Build_TheStateAndTaxAreaConditions_KeepTheirRows()
    {
        var lines = new[]
        {
            Taxable(1, "IV", 1, 100m, 9.5m),
            Taxable(2, "IV", 2, 200m, 17.25m),
            Taxable(3, "IV", 3, 300m, 26.63m),
            Exempt(4, "IV", "NY", "N-1", 50m),
        };

        SalesTaxReport.Build(lines, "ny", null, "USD", Rounder).Select(r => (r.StateCode, r.TaxAreaCode, r.TaxExemptionCertNo))
            .Should().Equal(("NY", null, "N-1"), ("NY", "NY-NYC", null));
        SalesTaxReport.Build(lines, null, 2, "USD", Rounder).Select(r => r.TaxAreaCode).Should().Equal("CA-SF");
        SalesTaxReport.Build(lines, "NY", 2, "USD", Rounder).Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public void Build_LeavesOutOtherTaxKinds_AndAnExemptLineWithoutACertificateHasNone()
    {
        var lines = new[]
        {
            Taxable(1, "IV", 1, 100m, 9.5m),
            new SalesTaxLine(2, "IV", TaxKind.VatStandard, null, null, null, null, "CA", null, 1m, 1000m, 100m),
            new SalesTaxLine(3, "IV", "NONE", null, null, null, null, "CA", null, 1m, 10m, 0m),
            // A certificate number on a taxable line's document is not the line's
            new SalesTaxLine(4, "IV", TaxKind.SalesTax, 1, "CA-LA", "Los Angeles", "CA", "NV", "R-9", 1m, 10m, 0.95m),
            Exempt(5, "IV", "ca ", null, 25m),
        };

        var rows = SalesTaxReport.Build(lines, null, null, "USD", Rounder);

        rows.Select(r => (r.StateCode, r.TaxAreaCode, r.TaxExemptionCertNo, r.TaxableAmt, r.ExemptAmt, r.TaxAmt)).Should().Equal(
            ("CA", null, null, 0m, 25m, 0m),
            ("CA", "CA-LA", null, 110m, 0m, 10.45m));
    }

    [Fact, Trait("Id", "SD-UT-981"), Trait("Rule", "SD-BR-981")]
    public void Build_ConvertsEachLineToTheBaseCurrency_WithItsDocumentRate()
    {
        // 100.05 CAD at 0.7333 = 73.366665 → 73.37 USD; tax 9.51 CAD → 6.973983 → 6.97 USD
        var lines = new[] { Taxable(1, "IV", 1, 100.05m, 9.51m) with { ExchangeRate = 0.7333m }, Taxable(2, "IV", 1, 10m, 0.95m) };

        var row = SalesTaxReport.Build(lines, null, null, "USD", Rounder).Single();

        (row.TaxableAmt, row.TaxAmt).Should().Be((83.37m, 7.92m));
    }

    [Fact, Trait("Id", "SD-UT-982"), Trait("Rule", "SD-BR-982")]
    public void Period_WithoutDates_IsThisMonthToToday()
    {
        SalesTaxReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 12, 1), Today));
        SalesTaxReport.Period(null, new DateOnly(2026, 11, 20), Today).Should().Be((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 20)));
        SalesTaxReport.Period(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31), Today)
            .Should().Be((new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31)));
    }

    private static SalesTaxLine Taxable(long id, string type, long area, decimal supply, decimal tax)
    {
        var (code, name, state) = area switch
        {
            1 => ("CA-LA", "Los Angeles", "CA"),
            2 => ("CA-SF", "San Francisco", "CA"),
            _ => ("NY-NYC", "New York City", "NY"),
        };
        return new SalesTaxLine(id, type, TaxKind.SalesTax, area, code, name, state, "ZZ", null, 1m, supply, tax);
    }

    private static SalesTaxLine Exempt(long id, string type, string shipState, string? certNo, decimal supply) =>
        new(id, type, TaxKind.SalesTaxExempt, null, null, null, null, shipState, certNo, 1m, supply, 0m);
}
