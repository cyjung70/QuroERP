using FluentAssertions;
using QuroErp.Domain.Mm.Reports;

namespace QuroErp.Domain.Tests.Mm.Reports;

/// <summary>Vendor transaction report rules (MM-BR-976).</summary>
public class VendorTransactionReportTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Fact, Trait("Id", "MM-UT-976"), Trait("Rule", "MM-BR-976")]
    public void Period_WithoutDates_IsTheLast120Days()
    {
        VendorTransactionReport.Period(null, null, Today).Should().Be((new DateOnly(2026, 8, 10), Today));
        VendorTransactionReport.Period(null, new DateOnly(2026, 12, 31), Today).Should().Be((new DateOnly(2026, 9, 2), new DateOnly(2026, 12, 31)));
        VendorTransactionReport.Period(new DateOnly(2026, 10, 1), null, Today).Should().Be((new DateOnly(2026, 10, 1), Today));
    }

    [Fact, Trait("Id", "MM-UT-976"), Trait("Id", "MM-UC-027-T01"), Trait("Rule", "MM-BR-976")]
    public void Order_IsLatestFirst_ThenTheBusinessFlow_ThenTheNumberLatestFirst()
    {
        VendorTransaction[] documents =
        [
            new("PY", 1, "CP2611000001", new(2026, 11, 5), 300m, "USD"),
            new("PO", 2, "PO2611000001", new(2026, 11, 1), 1000m, "USD"),
            new("SI", 3, "VI2611000001", new(2026, 11, 5), 1000m, "USD"),
            new("GR", 4, "GR2611000001", new(2026, 11, 5), 1000m, "USD"),
            new("PO", 5, "PO2611000002", new(2026, 11, 1), 20m, "KRW"),
            new("VR", 6, "VI2611000002", new(2026, 11, 7), -50m, "USD"),
        ];

        VendorTransactionReport.Order(documents).Select(d => d.TransNo).Should().Equal(
            "VI2611000002", "GR2611000001", "VI2611000001", "CP2611000001", "PO2611000002", "PO2611000001");
    }

    [Theory, Trait("Id", "MM-UT-976"), Trait("Rule", "MM-BR-976")]
    [InlineData(-50), InlineData(50)]
    public void ADebitMemo_IsNegative_UnderTheVendorReturnType_HoweverItIsStored(int stored)
    {
        VendorTransaction[] documents =
        [
            new("VR", 1, "VI2611000002", new(2026, 11, 7), stored, "USD"),
            new("SI", 2, "VI2611000001", new(2026, 11, 5), 1000m, "USD"),
            new("PY", 3, "CP2611000001", new(2026, 11, 6), 0m, "USD"),
        ];

        VendorTransactionReport.Order(documents).Select(d => (d.TransType, d.Amount)).Should().Equal(
            ("VR", -50m), ("PY", 0m), ("SI", 1000m));
    }
}
