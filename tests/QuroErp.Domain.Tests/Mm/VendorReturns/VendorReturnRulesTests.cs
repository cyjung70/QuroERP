using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.GoodsReceipts;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Mm.SupplierInvoices;
using QuroErp.Domain.Mm.VendorReturns;

namespace QuroErp.Domain.Tests.Mm.VendorReturns;

/// <summary>Vendor return rules (MM-UC-033-T04, docs/business-rules/MM/vendor-return.md).</summary>
public class VendorReturnRulesTests
{
    private const long Receipt = 50;
    private const long Line = 100;
    private const long ServiceLine = 101;
    private const long LotLine = 102;
    private const long Warehouse = 7;
    private const long Vat10 = 1;

    private static readonly DateOnly GrDt = new(2026, 11, 4);
    private static readonly DateOnly ReturnDt = new(2026, 11, 25);
    private static readonly AmountRounder Rounder = new([new Currency("USD", 2), new Currency("EUR", 2)]);
    private static readonly SupplierInvoiceSettings UsdBase = new("USD", TaxCalcMode.Document);

    private static readonly DecimalPolicy Decimals = new(
        "US", [new DecimalSetting(DecimalModule.Mm, 2, RoundingMode.HalfUp)], [new CountryDecimal("US", DecimalModule.Mm, 2)],
        new Dictionary<string, string?> { ["USD"] = "US", ["EUR"] = null });

    private static ReturnGoodsReceipt Gr(long? vendor = 9) => new(Receipt, "GR2611000001", vendor, GrDt, 3);

    // 10 received at cost 100: 4 invoiced, 1 returned already; a service line; a lot-managed line
    private static Dictionary<long, ReturnReceiptLine> Lines(string? lotNo = "L1", long? lotId = 900) => new()
    {
        [Line] = new(Line, Receipt, 1, 1000, "BOLT", "INVENTORY", false, Warehouse, 70, 800, "*", 10m, 1m, 4m, 100m),
        [ServiceLine] = new(ServiceLine, Receipt, 2, 1001, "FREIGHT", "SERVICE", false, Warehouse, 70, 801, "*", 1m, 0m, 0m, null),
        [LotLine] = new(LotLine, Receipt, 3, 1002, "RESIN", "INVENTORY", true, Warehouse, 70, lotId, lotNo, 5m, 0m, 0m, 20m),
    };

    private static IReadOnlyList<VendorReturnLine> Check(
        ReturnGoodsReceipt? receipt = null, DateOnly? returnDt = null, Dictionary<long, ReturnReceiptLine>? lines = null,
        params VendorReturnLineInput[] input) =>
        VendorReturnRules.Check(receipt ?? Gr(), returnDt ?? ReturnDt, input, lines ?? Lines(), Decimals);

    // The code and the args, joined, of the error an action throws
    private static (string Code, string Args) ErrorOf(Action act)
    {
        var e = act.Should().Throw<DomainException>().Which;
        return (e.Code, string.Join(",", e.Args.Select(a => Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Fact, Trait("Id", "MM-UT-781"), Trait("Rule", "MM-BR-781")]
    public void TheReturn_TakesLinesOfItsOwnReceipt_WhichHasAVendor()
    {
        var otherReceiptLine = Lines();
        otherReceiptLine[Line] = otherReceiptLine[Line] with { GoodsReceiptId = 51 };

        ErrorOf(() => Check(Gr(vendor: null), null, null, new VendorReturnLineInput(Line, null, 1m))).Code.Should().Be(VendorReturnRules.ReceiptCode);
        ErrorOf(() => Check(null, null, otherReceiptLine, new VendorReturnLineInput(Line, null, 1m))).Code.Should().Be(VendorReturnRules.ReceiptCode);
        ErrorOf(() => Check(null, null, null, new VendorReturnLineInput(999, null, 1m))).Code.Should().Be(VendorReturnRules.ReceiptCode);
        ErrorOf(() => Check(null, null, null)).Should().Be((VendorReturnRules.RequiredCode, "lines"));
    }

    [Fact, Trait("Id", "MM-UT-782"), Trait("Rule", "MM-BR-782")]
    public void ReturnNumbers_AreVrYymmAndSixDigits()
    {
        DocumentNumberFormat.VendorReturn.Next(ReturnDt, null).Should().Be("VR2611000001");
        DocumentNumberFormat.VendorReturn.Next(ReturnDt, "VR2611000041").Should().Be("VR2611000042");
        DocumentNumberFormat.VendorReturn.Next(new DateOnly(2026, 12, 1), "VR2611000041").Should().Be("VR2612000001");
    }

    [Fact, Trait("Id", "MM-UT-783"), Trait("Rule", "MM-BR-783"), Trait("Rule", "MM-BR-008")]
    public void Qty_IsAbove0_UpToTheReturnableQty_OfAnInventoryLine_OncePerReceiptLine()
    {
        Check(input: new VendorReturnLineInput(Line, null, 9m)).Single().ReturnQty.Should().Be(9m);

        ErrorOf(() => Check(input: new VendorReturnLineInput(Line, null, 9.5m))).Should().Be((VendorReturnRules.QtyCode, "1,9"));
        ErrorOf(() => Check(input: new VendorReturnLineInput(Line, null, 0m))).Code.Should().Be(VendorReturnRules.QtyCode);
        ErrorOf(() => Check(input: new VendorReturnLineInput(Line, null, -1m))).Code.Should().Be(VendorReturnRules.QtyCode);
        ErrorOf(() => Check(input: new VendorReturnLineInput(ServiceLine, null, 1m))).Should().Be((VendorReturnRules.QtyCode, "1,1"));
        ErrorOf(() => Check(input: [new(Line, null, 1m), new(Line, null, 1m)])).Should().Be((VendorReturnRules.QtyCode, "2,9"));
        ErrorOf(() => Check(input: new VendorReturnLineInput(Line, null, 1.234m))).Code.Should().Be("BC-E-423");
    }

    [Fact, Trait("Id", "MM-UT-784"), Trait("Rule", "MM-BR-784")]
    public void ReturnDate_IsNotBeforeTheReceiptDate()
    {
        Check(returnDt: GrDt, input: new VendorReturnLineInput(Line, null, 1m)).Should().ContainSingle();

        ErrorOf(() => Check(returnDt: GrDt.AddDays(-1), input: new VendorReturnLineInput(Line, null, 1m)))
            .Should().Be((VendorReturnRules.DateCode, "2026-11-04"));
    }

    [Fact, Trait("Id", "MM-UT-785"), Trait("Rule", "MM-BR-785"), Trait("Rule", "MM-BR-703"), Trait("Rule", "MM-BR-713")]
    public void Lines_LeaveTheReceiptLinesWarehouseLocationAndLot_AtTheReceiptCost_OrLocationStarInAnotherWarehouse()
    {
        var lines = Check(input: [new(Line, null, 2m), new(LotLine, 8, 1m)]);

        lines.Select(l => (l.Seq, l.WarehouseId, l.LocationId, l.LotId, l.CostPrc))
            .Should().Equal((1, Warehouse, (long?)70, 800L, 100m), (2, 8L, (long?)null, 900L, 20m));
    }

    [Fact, Trait("Id", "MM-UT-355"), Trait("Rule", "MM-BR-355"), Trait("Rule", "MM-BR-785"), Trait("Rule", "MM-BR-363")]
    public void ALotManagedLine_WithoutALot_IsMmE355()
    {
        ErrorOf(() => Check(lines: Lines(lotNo: "*"), input: new VendorReturnLineInput(LotLine, null, 1m)))
            .Should().Be((LotRules.RequiredCode, "RESIN"));
        ErrorOf(() => Check(lines: Lines(lotNo: null, lotId: null), input: new VendorReturnLineInput(LotLine, null, 1m)))
            .Code.Should().Be(LotRules.RequiredCode);
    }

    [Theory, Trait("Id", "MM-UT-786"), Trait("Rule", "MM-BR-786"), Trait("Rule", "MM-BR-753")]
    [InlineData(3, 0)]
    [InlineData(5, 0)]
    [InlineData(7, 2)]
    [InlineData(9, 4)]
    public void TheUninvoicedQty_IsTakenFirst_TheRestIsTheDebitQty(int returnQty, int debitQty)
    {
        // 10 received, 1 returned, 4 invoiced: 5 uninvoiced
        Check(input: new VendorReturnLineInput(Line, null, returnQty)).Single().DebitQty.Should().Be(debitQty);
        VendorReturnRules.DebitQty(returnQty, -1m).Should().Be(returnQty);
    }

    [Fact, Trait("Id", "MM-UT-787"), Trait("Rule", "MM-BR-787")]
    public void TheDebit_TakesTheNewestInvoiceLinesFirst_AfterWhatEarlierDebitMemosTook()
    {
        var newest = Source(10, new DateOnly(2026, 11, 20), 3m, 110m);
        var older = Source(11, new DateOnly(2026, 11, 10), 4m, 105m);

        VendorReturnRules.AllocateDebit(1, [newest, older], 0m, 5m).Select(p => (p.Source.SupplierInvoiceId, p.Qty))
            .Should().Equal((10L, 3m), (11L, 2m));
        VendorReturnRules.AllocateDebit(1, [newest, older], 2m, 3m).Select(p => (p.Source.SupplierInvoiceId, p.Qty))
            .Should().Equal((10L, 1m), (11L, 2m));
        ErrorOf(() => VendorReturnRules.AllocateDebit(2, [newest, older], 6m, 2m)).Should().Be((VendorReturnRules.QtyCode, "2,1"));
    }

    [Fact, Trait("Id", "MM-UT-787"), Trait("Rule", "MM-BR-787"), Trait("Rule", "MM-BR-758"), Trait("Rule", "MM-BR-761")]
    public void TheDebitMemo_IsNegative_AtTheInvoicePriceAndRate_AndUndoesItsShareOfThePriceVariance()
    {
        var source = Source(10, new DateOnly(2026, 11, 20), 4m, 110m) with { CurrencyCode = "EUR", ExchangeRate = 1.2m };
        var receipt = new InvoiceReceiptLine(
            Line, "GR2611000001", 1, 9, "EUR", 1.2m, 1000, "INVENTORY", Warehouse, 800, 10m, 100m, Vat10, TaxKind.VatStandard, 1000m, 100m,
            true, 4m, 0m, null, null);

        var memo = VendorReturnRules.BuildDebitMemo(
            9, "VR2611000001", ReturnDt, "back", [(1, new DebitPick(source, 2m))],
            new Dictionary<long, InvoiceReceiptLine> { [Line] = receipt },
            new Dictionary<long, ReceiptTaxCode> { [Vat10] = new(new(Vat10, 10m, false), TaxKind.VatStandard) }, UsdBase, Rounder)!;

        (memo.Header.RefNo, memo.Header.InvoiceDt, memo.Header.DueDt, memo.Header.CurrencyCode, memo.Header.ExchangeRate)
            .Should().Be(("VR2611000001", ReturnDt, ReturnDt, "EUR", 1.2m));
        memo.Lines.Select(l => (l.ReturnSeq, l.Line.Qty, l.Line.Prc, l.Line.SupplyAmt, l.Line.TaxAmt, l.Line.PvAmt))
            .Should().Equal((1, -2m, 110m, -220m, -22m, -24m));
        (memo.Totals.SupplyAmt, memo.Totals.TaxAmt, memo.Totals.TotAmt, memo.Totals.TotBaseAmt).Should().Be((-220m, -22m, -242m, -290.4m));
        SupplierInvoiceRules.StatusOf(false, memo.Totals.TotAmt, memo.Totals.TotAmt).Should().Be(SupplierInvoiceStatus.Open);
        VendorReturnRules.BuildDebitMemo(9, "VR", ReturnDt, null, [], new Dictionary<long, InvoiceReceiptLine>(),
            new Dictionary<long, ReceiptTaxCode>(), UsdBase, Rounder).Should().BeNull();
    }

    [Fact, Trait("Id", "MM-UT-789"), Trait("Rule", "MM-BR-789")]
    public void OnlyASavedReturn_WhoseDebitMemoIsNotCleared_CanBeVoided()
    {
        VendorReturnRules.CanVoid(VendorReturnStatus.Open, "VR1", null).Should().BeTrue();
        VendorReturnRules.CanVoid(VendorReturnStatus.Open, "VR1", 0m).Should().BeTrue();
        VendorReturnRules.CanVoid(VendorReturnStatus.Open, "VR1", -50m).Should().BeFalse();
        ErrorOf(() => VendorReturnRules.CanVoid(VendorReturnStatus.Void, "VR1", null)).Should().Be((VendorReturnRules.VoidCode, "VR1"));
    }

    private static DebitSource Source(long invoiceId, DateOnly invoiceDt, decimal qty, decimal prc) =>
        new(Line, invoiceId, $"VI{invoiceId}", invoiceDt, "USD", 1m, qty, prc, Vat10, true);
}
