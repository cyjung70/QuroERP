using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Lots;
using QuroErp.Domain.Sd.SalesReturns;

namespace QuroErp.Domain.Tests.Sd.SalesReturns;

/// <summary>Sales return rules (SD-UC-052-T04, docs/business-rules/SD/sales-return.md).</summary>
public class SalesReturnRulesTests
{
    private const long Shipment = 50;
    private const long Line = 100;
    private const long ServiceLine = 101;
    private const long KitLine = 102;
    private const long LotLine = 103;
    private const long Warehouse = 7;
    private const long Kit = 1003;
    private const long ComponentA = 2001;
    private const long ComponentB = 2002;

    private static readonly DateOnly ShipDt = new(2026, 11, 4);
    private static readonly DateOnly ReturnDt = new(2026, 11, 25);

    private static readonly DecimalPolicy Decimals = new(
        "US", [new DecimalSetting(DecimalModule.Sd, 2, RoundingMode.HalfUp)], [new CountryDecimal("US", DecimalModule.Sd, 2)],
        new Dictionary<string, string?> { ["USD"] = "US" });

    private static ReturnShipment Sh(string status = "OP") => new(Shipment, "SH0000001", 9, status, ShipDt, 3, "USD");

    // 10 shipped: 4 billed, 1 returned already from the unbilled qty; a service line; a Kit line of 2 shipped; a lot-managed line
    private static Dictionary<long, ReturnShipmentLine> Lines() => new()
    {
        [Line] = new(Line, Shipment, 1, 1000, "BOLT", "INVENTORY", false, Warehouse, 70, 800, "*", 10m, 4m, 1m, 1m),
        [ServiceLine] = new(ServiceLine, Shipment, 2, 1001, "FREIGHT", "SERVICE", false, Warehouse, 70, 801, "*", 1m, 1m, 0m, 0m),
        [KitLine] = new(KitLine, Shipment, 3, Kit, "KIT", "KIT", false, Warehouse, 70, 802, "*", 2m, 2m, 0m, 0m),
        [LotLine] = new(LotLine, Shipment, 4, 1004, "RESIN", "INVENTORY", true, Warehouse, 71, 900, "L1", 5m, 0m, 0m, 0m),
    };

    // Line 1 left at 40; the Kit's components: A 2 per Kit from two lots at 10 and 12, B 1 per Kit at 5; the lot line at 20
    private static ILookup<int, ShipmentIssue> Issues() => new ShipmentIssue[]
    {
        new(1, 1, 1000, null, 10m, 40m, 70, 800),
        new(2, 3, ComponentA, Kit, 3m, 10m, 70, 910),
        new(3, 3, ComponentA, Kit, 1m, 12m, 72, 911),
        new(4, 3, ComponentB, Kit, 2m, 5m, 70, 912),
        new(5, 4, 1004, null, 5m, 20m, 71, 900),
    }.ToLookup(i => i.RefSeq);

    private static IReadOnlyList<SalesReturnLine> Check(
        ReturnShipment? shipment = null, long? customerId = null, DateOnly? returnDt = null, params SalesReturnLineInput[] input) =>
        SalesReturnRules.Check(shipment ?? Sh(), customerId, returnDt ?? ReturnDt, input, Lines(), Issues(), Decimals);

    private static (string Code, string Args) ErrorOf(Action act)
    {
        var e = act.Should().Throw<DomainException>().Which;
        return (e.Code, string.Join(",", e.Args.Select(a => Convert.ToString(a, System.Globalization.CultureInfo.InvariantCulture))));
    }

    [Fact, Trait("Id", "SD-UT-551"), Trait("Rule", "SD-BR-551")]
    public void TheReturn_TakesLinesOfOneShipmentOfItsCustomer_ThatIsNotVoid()
    {
        var foreign = new SalesReturnLineInput(999, null, 1m);

        ErrorOf(() => Check(Sh("VO"), null, null, new SalesReturnLineInput(Line, null, 1m))).Should().Be((SalesReturnRules.ShipmentCode, "50"));
        ErrorOf(() => Check(null, 8, null, new SalesReturnLineInput(Line, null, 1m))).Code.Should().Be(SalesReturnRules.ShipmentCode);
        ErrorOf(() => Check(null, null, null, foreign)).Code.Should().Be(SalesReturnRules.ShipmentCode);
        Check(null, 9, null, new SalesReturnLineInput(Line, null, 1m)).Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UT-553"), Trait("Rule", "SD-BR-553"), Trait("Rule", "SD-BR-112")]
    public void TheQty_IsAbove0_UpToTheReturnableQty_OfAStockLine_Once()
    {
        ErrorOf(() => Check(input: new SalesReturnLineInput(Line, null, 10m))).Should().Be((SalesReturnRules.QtyCode, "1,9"));
        ErrorOf(() => Check(input: new SalesReturnLineInput(Line, null, 0m))).Should().Be((SalesReturnRules.QtyCode, "1,9"));
        ErrorOf(() => Check(input: new SalesReturnLineInput(ServiceLine, null, 1m))).Code.Should().Be(SalesReturnRules.QtyCode);
        ErrorOf(() => Check(input: [new(Line, null, 1m), new(Line, null, 1m)])).Should().Be((SalesReturnRules.QtyCode, "2,9"));
        ErrorOf(() => Check(input: new SalesReturnLineInput(Line, null, 1.234m))).Code.Should().Be("BC-E-423");
        ErrorOf(() => Check()).Should().Be((SalesReturnRules.RequiredCode, "lines"));
        Check(input: new SalesReturnLineInput(Line, null, 9m)).Single().ReturnQty.Should().Be(9m);
    }

    [Fact, Trait("Id", "SD-UT-554"), Trait("Rule", "SD-BR-554")]
    public void TheReturnDate_IsNotBeforeTheShipment()
    {
        ErrorOf(() => Check(returnDt: ShipDt.AddDays(-1), input: new SalesReturnLineInput(Line, null, 1m)))
            .Should().Be((SalesReturnRules.DateCode, "2026-11-04"));
        Check(returnDt: ShipDt, input: new SalesReturnLineInput(Line, null, 1m)).Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UT-555"), Trait("Rule", "SD-BR-555"), Trait("Id", "MM-UT-359"), Trait("Rule", "MM-BR-703")]
    public void ALine_ComesBackAtItsIssueCost_IntoItsWarehouseLocationAndLot_OrAnotherWarehousesLocationStar()
    {
        var same = Check(input: new SalesReturnLineInput(Line, null, 3m)).Single();
        var other = Check(input: new SalesReturnLineInput(Line, 8, 3m)).Single();

        (same.WarehouseId, same.LocationId, same.LotId, same.CostPrc).Should().Be((Warehouse, (long?)70, 800L, 40m));
        same.Receipts.Should().Equal(new ReturnReceipt(1, 1000, null, Warehouse, 70, 800, null, 3m, 40m));
        (other.WarehouseId, other.LocationId).Should().Be((8L, (long?)null));
        other.Receipts.Single().Should().Be(new ReturnReceipt(1, 1000, null, 8, null, 800, null, 3m, 40m));
    }

    [Fact, Trait("Id", "SD-UT-555"), Trait("Rule", "MM-BR-007")]
    public void AKitLine_BringsBackItsComponents_AtTheCostAndLotTheyLeftAt_AfterWhatEarlierReturnsTook()
    {
        var first = Check(input: new SalesReturnLineInput(KitLine, null, 1m)).Single();
        var lines = Lines();
        lines[KitLine] = lines[KitLine] with { ReturnedQty = 1m };
        var second = SalesReturnRules.Check(Sh(), null, ReturnDt, [new(KitLine, null, 1m)], lines, Issues(), Decimals).Single();

        first.Receipts.Should().Equal(
            new ReturnReceipt(1, ComponentA, Kit, Warehouse, 70, 910, null, 2m, 10m),
            new ReturnReceipt(1, ComponentB, Kit, Warehouse, 70, 912, null, 1m, 5m));
        first.CostPrc.Should().Be(25m);
        // A's first issue has 1 left; the rest comes from its second lot
        second.Receipts.Should().Equal(
            new ReturnReceipt(1, ComponentA, Kit, Warehouse, 70, 910, null, 1m, 10m),
            new ReturnReceipt(1, ComponentA, Kit, Warehouse, 72, 911, null, 1m, 12m),
            new ReturnReceipt(1, ComponentB, Kit, Warehouse, 70, 912, null, 1m, 5m));
        second.CostPrc.Should().Be(27m);
    }

    [Fact, Trait("Id", "MM-UT-359"), Trait("Rule", "MM-BR-359"), Trait("Id", "MM-UT-355"), Trait("Rule", "MM-BR-355")]
    public void ALotManagedLine_TakesItsShipmentLot_OrTheLotTheUserNames()
    {
        var own = Check(input: new SalesReturnLineInput(LotLine, null, 2m, " ")).Single().Receipts.Single();
        var named = Check(input: new SalesReturnLineInput(LotLine, null, 2m, " l2 ")).Single().Receipts.Single();
        var noIssue = Lines();

        (own.LotId, own.LotNo, own.Prc).Should().Be(((long?)900, (string?)null, 20m));
        (named.LotId, named.LotNo).Should().Be(((long?)null, "L2"));
        // A stock line with no issue in force has no cost or lot to come back with
        ErrorOf(() => SalesReturnRules.Check(
                Sh(), null, ReturnDt, [new(LotLine, null, 1m)], noIssue, Array.Empty<ShipmentIssue>().ToLookup(i => i.RefSeq), Decimals))
            .Should().Be((LotRules.RequiredCode, "RESIN"));
    }

    [Fact, Trait("Id", "SD-UT-556"), Trait("Rule", "SD-BR-556")]
    public void TheUnbilledQty_IsTakenFirst_TheRestIsCredited()
    {
        // 10 shipped − 4 billed − 1 already returned unbilled = 5 left to bill
        var line = Check(input: new SalesReturnLineInput(Line, null, 7m)).Single();

        (line.UnbilledQty, line.CreditQty).Should().Be((5m, 2m));
        SalesReturnRules.UnbilledPart(3m, 5m).Should().Be(3m);
        SalesReturnRules.UnbilledPart(3m, -1m).Should().Be(0m);
    }

    [Fact, Trait("Id", "SD-UT-557"), Trait("Rule", "SD-BR-557"), Trait("Rule", "SD-BR-231")]
    public void TheCreditQty_TakesTheNewestInvoiceLinesFirst_AfterWhatEarlierReturnsCredited_AtTheirNetPrice()
    {
        var newest = Source(11, 3m, 110m);
        var older = Source(10, 5m, 100m);

        SalesReturnRules.AllocateCredit(1, [newest, older], 0m, 4m).Should().Equal(new CreditPick(newest, 3m), new CreditPick(older, 1m));
        SalesReturnRules.AllocateCredit(1, [newest, older], 2m, 2m).Should().Equal(new CreditPick(newest, 1m), new CreditPick(older, 1m));
        ErrorOf(() => SalesReturnRules.AllocateCredit(1, [newest, older], 7m, 2m)).Should().Be((SalesReturnRules.QtyCode, "1,1"));
        SalesReturnRules.NetPrice(100m, -10m).Should().Be(90m);
        SalesReturnRules.NetPrice(33.333333m, -33m).Should().Be(22.333333m);
    }

    [Fact, Trait("Id", "SD-UT-558"), Trait("Rule", "SD-BR-558")]
    public void ACreditMemoAReturnMade_IsNotChangedOnTheCreditMemoScreen()
    {
        ErrorOf(() => SalesReturnRules.EnsureMemoEditable("CM2611000001", 5)).Should().Be((SalesReturnRules.MemoLockedCode, "CM2611000001"));
        SalesReturnRules.EnsureMemoEditable("CM2611000002", null);
    }

    [Fact, Trait("Id", "SD-UT-559"), Trait("Rule", "SD-BR-559")]
    public void AReturn_IsVoidedOnce_AndNotWhileItsCreditMemoIsApplied()
    {
        SalesReturnRules.CanVoid(SalesReturnStatus.Open, "SR2611000001", null, null).Should().BeTrue();
        SalesReturnRules.CanVoid(SalesReturnStatus.Open, "SR2611000001", -100m, -100m).Should().BeTrue();
        SalesReturnRules.CanVoid(SalesReturnStatus.Open, "SR2611000001", -100m, -40m).Should().BeFalse();
        ErrorOf(() => SalesReturnRules.CanVoid(SalesReturnStatus.Void, "SR2611000001", null, null))
            .Should().Be((SalesReturnRules.VoidCode, "SR2611000001"));
    }

    [Fact, Trait("Id", "SD-UT-560"), Trait("Rule", "SD-BR-560"), Trait("Rule", "SD-BR-208")]
    public void TheReasons_AreEightCheckBoxes_UncheckedUnlessSent()
    {
        QuroErp.Domain.Sd.CreditMemos.CreditMemoRules.Reasons([true, false, true]).Should().Equal(true, false, true, false, false, false, false, false);
        QuroErp.Domain.Sd.CreditMemos.CreditMemoRules.Reasons(null).Should().HaveCount(8).And.OnlyContain(r => !r);
    }

    [Fact, Trait("Id", "SD-UT-561"), Trait("Rule", "SD-BR-561")]
    public void AShipmentWithAReturn_IsNotVoided()
    {
        ErrorOf(() => SalesReturnRules.EnsureNotReturned("SH0000001", true)).Should().Be((SalesReturnRules.ShipmentReturnedCode, "SH0000001"));
        SalesReturnRules.EnsureNotReturned("SH0000001", false);
    }

    [Fact, Trait("Id", "SD-UT-552"), Trait("Rule", "SD-BR-552")]
    public void TheNumber_IsSrYymmAndSixDigits()
    {
        DocumentNumberFormat.SalesReturn.Next(ReturnDt, null).Should().Be("SR2611000001");
        DocumentNumberFormat.SalesReturn.Next(ReturnDt, "SR2611000041").Should().Be("SR2611000042");
    }

    private static CreditSource Source(long invoice, decimal qty, decimal prc) =>
        new(Line, invoice, "DN" + invoice, ShipDt, "USD", 1m, qty, prc, 0m, 1, Warehouse, "DEMO_A");
}
