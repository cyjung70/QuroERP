using FluentAssertions;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.UnplannedReceipts;

namespace QuroErp.Domain.Tests.Mm.UnplannedReceipts;

/// <summary>Unplanned receipt line and change rules (unplanned-receipt.md MM-BR-201~206).</summary>
public class UnplannedReceiptRulesTests
{
    private static readonly UnplannedReceiptItem Bolt = new(7, "BOLT", "INVENTORY", "Y");

    private static UnplannedReceiptLineInput Line(decimal? qty = 2m, decimal? amount = 10m, long? itemId = 7) =>
        new(itemId, qty, amount, null, null, null, null);

    private static DomainException Fails(Action act) => FluentActions.Invoking(act).Should().Throw<DomainException>().Which;

    [Theory, Trait("Id", "MM-UT-201"), Trait("Rule", "MM-BR-201")]
    [InlineData(0)]
    [InlineData(-1)]
    public void EnsureLine_QtyNotAboveZero_IsMmE201(decimal qty)
    {
        var error = Fails(() => UnplannedReceiptRules.EnsureLine(3, Line(qty), Bolt));

        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.QtyCode, new object[] { 3 }));
    }

    [Theory, Trait("Id", "MM-UT-202"), Trait("Rule", "MM-BR-202"), Trait("Rule", "MM-BR-008")]
    [InlineData("SERVICE", "Y")]
    [InlineData("INVENTORY", "N")]
    public void EnsureLine_AServiceOrAnItemNotInUse_IsMmE202WithTheItemCode(string type, string validFlag)
    {
        var error = Fails(() => UnplannedReceiptRules.EnsureLine(2, Line(), Bolt with { Type = type, ValidFlag = validFlag }));

        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.ItemCode, new object[] { 2, "BOLT" }));
    }

    [Fact, Trait("Id", "MM-UT-202"), Trait("Rule", "MM-BR-202")]
    public void EnsureLine_AnUnknownItem_IsMmE202WithTheId()
    {
        var error = Fails(() => UnplannedReceiptRules.EnsureLine(1, Line(itemId: 99), null));

        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.ItemCode, new object[] { 1, 99L }));
    }

    // MM-BR-007: a Kit is received as its components, a Set and an inventory item as themselves
    [Theory, Trait("Id", "MM-UT-202"), Trait("Rule", "MM-BR-202"), Trait("Rule", "MM-BR-007")]
    [InlineData("INVENTORY", null)]
    [InlineData("KIT", "Y")]
    [InlineData("SET", "Y")]
    public void EnsureLine_AnItemThatKeepsStock_Passes(string type, string? validFlag)
    {
        FluentActions.Invoking(() => UnplannedReceiptRules.EnsureLine(1, Line(), Bolt with { Type = type, ValidFlag = validFlag }))
            .Should().NotThrow();
        (Bolt with { Type = type }).IsKit.Should().Be(type == "KIT");
    }

    [Fact, Trait("Id", "MM-UT-203"), Trait("Rule", "MM-BR-203")]
    public void EnsureLine_ANegativeAmount_IsMmE203_AndZeroIsAFreeReceipt()
    {
        var error = Fails(() => UnplannedReceiptRules.EnsureLine(4, Line(amount: -0.01m), Bolt));

        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.AmountCode, new object[] { 4 }));
        FluentActions.Invoking(() => UnplannedReceiptRules.EnsureLine(4, Line(amount: 0m), Bolt)).Should().NotThrow();
    }

    [Fact, Trait("Id", "MM-UT-203"), Trait("Rule", "MM-BR-203")]
    public void StockPrice_IsTheAmountOverTheQty()
    {
        UnplannedReceiptRules.StockPrice(4m, 10m).Should().Be(2.5m);
        UnplannedReceiptRules.StockPrice(3m, 0m).Should().Be(0m);
    }

    [Fact]
    public void EnsureLine_MissingItemQtyOrAmount_IsCommonE005()
    {
        Fails(() => UnplannedReceiptRules.EnsureLine(1, Line(itemId: null), null)).Code.Should().Be("Common-E-005");
        Fails(() => UnplannedReceiptRules.EnsureLine(1, Line(qty: null), Bolt)).Code.Should().Be("Common-E-005");
        Fails(() => UnplannedReceiptRules.EnsureLine(1, Line(amount: null), Bolt)).Code.Should().Be("Common-E-005");
    }

    [Fact, Trait("Id", "MM-UT-205"), Trait("Rule", "MM-BR-205")]
    public void EnsureDateChange_ADocumentWithLines_KeepsItsDate()
    {
        var day = new DateOnly(2026, 11, 4);

        var error = Fails(() => UnplannedReceiptRules.EnsureDateChange("UR2611000001", day, 1, day.AddDays(1)));

        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.DateChangedCode, new object[] { "UR2611000001" }));
        FluentActions.Invoking(() => UnplannedReceiptRules.EnsureDateChange("UR2611000001", day, 0, day.AddDays(1))).Should().NotThrow();
        FluentActions.Invoking(() => UnplannedReceiptRules.EnsureDateChange("UR2611000001", day, 2, day)).Should().NotThrow();
    }

    [Theory, Trait("Id", "MM-UT-206"), Trait("Rule", "MM-BR-206")]
    [InlineData(8L, null, null, null, null, null, null)]
    [InlineData(null, 3.0, null, null, null, null, null)]
    [InlineData(null, null, 11.0, null, null, null, null)]
    [InlineData(null, null, null, 2L, null, null, null)]
    [InlineData(null, null, null, null, 31L, null, null)]
    [InlineData(null, null, null, null, null, 41L, null)]
    [InlineData(null, null, null, null, null, null, "B1")]
    public void EnsureUnchanged_AnyChangedValue_IsMmE206(
        long? itemId, double? qty, double? amount, long? warehouseId, long? locationId, long? lotId, string? lotNo)
    {
        var stored = new StoredUnplannedReceiptLine(5, 2, 7, 2m, 10m, 1, 30, 40, "A1");
        var line = new UnplannedReceiptLineInput(
            itemId, (decimal?)qty, (decimal?)amount, warehouseId, locationId, lotId, lotNo);

        var error = Fails(() => UnplannedReceiptRules.EnsureUnchanged(stored, line));

        (error.Code, error.Args).Should().BeEquivalentTo((UnplannedReceiptRules.LineChangedCode, new object[] { 2 }));
    }

    [Fact, Trait("Id", "MM-UT-206"), Trait("Rule", "MM-BR-206")]
    public void EnsureUnchanged_TheSavedValuesOrNone_Pass()
    {
        var stored = new StoredUnplannedReceiptLine(5, 2, 7, 2m, 10m, 1, 30, 40, "A1");

        FluentActions.Invoking(() => UnplannedReceiptRules.EnsureUnchanged(stored, new(7, 2m, 10m, 1, 30, 40, " a1 "))).Should().NotThrow();
        FluentActions.Invoking(() => UnplannedReceiptRules.EnsureUnchanged(stored, new(null, null, null, null, null, null, null)))
            .Should().NotThrow();
    }
}
