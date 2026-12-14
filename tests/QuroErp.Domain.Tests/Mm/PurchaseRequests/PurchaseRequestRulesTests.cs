using FluentAssertions;
using QuroErp.Domain.Bc.FieldPolicies;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Domain.Mm.PurchaseRequests;

namespace QuroErp.Domain.Tests.Mm.PurchaseRequests;

/// <summary>Purchase request rules (MM-UC-031-T04, docs/business-rules/MM/purchase-request.md).</summary>
public class PurchaseRequestRulesTests
{
    private const long Bolt = 10;
    private const long Freight = 11;
    private const long Kit = 12;
    private const long Warehouse = 7;
    private const long Vendor = 9;
    private const string RequestNo = "PR2612000001";

    private static readonly DateOnly RequestDt = new(2026, 12, 14);

    private static readonly Dictionary<long, string> ItemTypes = new() { [Bolt] = "INVENTORY", [Freight] = "SERVICE", [Kit] = "KIT" };

    private static PurchaseRequestHeader Header(DateOnly? needDt) => new(1, RequestDt, needDt, null);

    private static PurchaseRequestLineInput Line(long item = Bolt, decimal qty = 5m, long? id = null) => new(id, item, qty, Warehouse, null);

    [Fact, Trait("Id", "MM-UT-551"), Trait("Rule", "MM-BR-551"), Trait("Rule", "MM-BR-014")]
    public void Check_NeedDateNotBeforeRequestDate_PositiveQty_PurchasableItem()
    {
        var ok = () => PurchaseRequestRules.Check(Header(RequestDt), [Line(), Line(Freight)], ItemTypes);
        var noNeedDate = () => PurchaseRequestRules.Check(Header(null), [Line()], ItemTypes);
        var needBefore = () => PurchaseRequestRules.Check(Header(RequestDt.AddDays(-1)), [Line()], ItemTypes);
        var zeroQty = () => PurchaseRequestRules.Check(Header(RequestDt), [Line(), Line(qty: 0m)], ItemTypes);
        var kit = () => PurchaseRequestRules.Check(Header(RequestDt), [Line(Kit)], ItemTypes);
        var unknown = () => PurchaseRequestRules.Check(Header(RequestDt), [Line(), Line(), Line(999)], ItemTypes);

        ok.Should().NotThrow();
        foreach (var (act, seq) in new[] { (noNeedDate, 0), (needBefore, 0), (zeroQty, 2), (kit, 1), (unknown, 3) })
        {
            var error = act.Should().Throw<DomainException>().Which;
            (error.Code, error.Args.Single()).Should().Be((PurchaseRequestRules.EntryCode, (object)seq));
        }
    }

    [Fact, Trait("Id", "MM-UT-552"), Trait("Rule", "MM-BR-552")]
    public void Number_IsPrYymmAndSixDigits_RestartingEveryMonth()
    {
        var format = DocumentNumberFormat.PurchaseRequest;

        format.Next(RequestDt, null).Should().Be("PR2612000001");
        format.Next(RequestDt, "PR2612000041").Should().Be("PR2612000042");
        format.Next(new DateOnly(2027, 1, 2), null).Should().Be("PR2701000001");
    }

    [Fact, Trait("Id", "MM-UT-553"), Trait("Rule", "MM-BR-553")]
    public void Status_FollowsTheOrderedQuantity_ClosedStaysClosed_AndCancelledOrdersDoNotCount()
    {
        var links = new[]
        {
            new PurchaseRequestOrderLink(1, 100, 3m, PoStatusCode.Approved),
            new PurchaseRequestOrderLink(1, 101, 2m, PoStatusCode.Draft),
            new PurchaseRequestOrderLink(1, 102, 4m, PoStatusCode.Cancelled),
        };

        PurchaseRequestRules.OrderedQty(links).Should().Be(5m);
        PurchaseRequestRules.OrderedQty(links.Where(l => l.PoStatus == PoStatusCode.Cancelled)).Should().Be(0m);
        PurchaseRequestRules.Status(closed: false, [0m, 0m]).Should().Be(PurchaseRequestStatus.Open);
        PurchaseRequestRules.Status(closed: false, [0m, 5m]).Should().Be(PurchaseRequestStatus.Ordered);
        PurchaseRequestRules.Status(closed: true, [5m]).Should().Be(PurchaseRequestStatus.Closed);
    }

    [Fact, Trait("Id", "MM-UT-553"), Trait("Rule", "MM-BR-553")]
    public void CloseIsForAnOpenRequest_ReopenForAClosedOne()
    {
        var closeClosed = () => PurchaseRequestRules.EnsureClosable(PurchaseRequestStatus.Closed, RequestNo);
        var reopenOpen = () => PurchaseRequestRules.EnsureReopenable(PurchaseRequestStatus.Ordered, RequestNo);

        FluentActions.Invoking(() => PurchaseRequestRules.EnsureClosable(PurchaseRequestStatus.Ordered, RequestNo)).Should().NotThrow();
        FluentActions.Invoking(() => PurchaseRequestRules.EnsureReopenable(PurchaseRequestStatus.Closed, RequestNo)).Should().NotThrow();
        closeClosed.Should().Throw<DomainException>().Which.Code.Should().Be(PurchaseRequestRules.ChangeCode);
        reopenOpen.Should().Throw<DomainException>().Which.Code.Should().Be(PurchaseRequestRules.ChangeCode);
    }

    [Fact, Trait("Id", "MM-UT-554"), Trait("Rule", "MM-BR-554")]
    public void IsImportable_OpenRemainingAndThisVendorOrNone()
    {
        PurchaseRequestRules.IsImportable(PurchaseRequestStatus.Open, 5m, 0m, null, Vendor).Should().BeTrue();
        PurchaseRequestRules.IsImportable(PurchaseRequestStatus.Ordered, 5m, 3m, Vendor, Vendor).Should().BeTrue();
        PurchaseRequestRules.IsImportable(PurchaseRequestStatus.Ordered, 5m, 5m, null, Vendor).Should().BeFalse("nothing remains");
        PurchaseRequestRules.IsImportable(PurchaseRequestStatus.Open, 5m, 0m, Vendor + 1, Vendor).Should().BeFalse("another vendor");
        PurchaseRequestRules.IsImportable(PurchaseRequestStatus.Closed, 5m, 0m, null, Vendor).Should().BeFalse("closed");
    }

    [Fact, Trait("Id", "MM-UT-554"), Trait("Rule", "MM-BR-554")]
    public void EnsureImport_BlocksMoreThanRemaining_ClosedRequests_OtherVendorsAndItems()
    {
        var ok = Import(qty: 3m, orderedElsewhere: 2m);

        FluentActions.Invoking(() => PurchaseRequestRules.EnsureImport([ok])).Should().NotThrow();
        foreach (var bad in new[]
        {
            Import(qty: 4m, orderedElsewhere: 2m),
            Import(status: PurchaseRequestStatus.Closed),
            Import(requestVendor: Vendor + 1),
            Import(items: [Freight]),
            Import(items: [Bolt, Freight]),
        })
        {
            var error = FluentActions.Invoking(() => PurchaseRequestRules.EnsureImport([ok, bad])).Should().Throw<DomainException>().Which;
            (error.Code, error.Args[0], error.Args[1]).Should().Be((PurchaseRequestRules.ImportCode, (object)RequestNo, (object)2));
        }
    }

    [Fact, Trait("Id", "MM-UT-554"), Trait("Rule", "MM-BR-554")]
    public void EnsureImport_AClosedRequest_StillLetsTheOrderKeepWhatItTook()
    {
        var keep = Import(status: PurchaseRequestStatus.Closed, qty: 2m, linkedBefore: 2m);
        var more = Import(status: PurchaseRequestStatus.Closed, qty: 3m, linkedBefore: 2m);

        FluentActions.Invoking(() => PurchaseRequestRules.EnsureImport([keep])).Should().NotThrow();
        FluentActions.Invoking(() => PurchaseRequestRules.EnsureImport([more])).Should().Throw<DomainException>()
            .Which.Code.Should().Be(PurchaseRequestRules.ImportCode);
    }

    [Fact, Trait("Id", "MM-UT-555"), Trait("Rule", "MM-BR-555")]
    public void OrderedQty_IsTheSumOfTheLinkedOrderLines()
    {
        PurchaseRequestRules.OrderedQty([]).Should().Be(0m);
        PurchaseRequestRules.OrderedQty([new(1, 100, 2m, PoStatusCode.Approved), new(1, 101, 1.5m, PoStatusCode.PartiallyReceived)])
            .Should().Be(3.5m);
        PurchaseRequestRules.RemainingQty(5m, 3.5m).Should().Be(1.5m);
    }

    [Fact, Trait("Id", "MM-UT-556"), Trait("Rule", "MM-BR-556")]
    public void OrderedLines_StayKeepTheirItemAndAtLeastTheOrderedQty()
    {
        var stored = new[] { new PurchaseRequestStoredLine(1, 1, Bolt, 3m), new PurchaseRequestStoredLine(2, 2, Freight, 0m) };

        FluentActions.Invoking(() => PurchaseRequestRules.EnsureLineChanges(stored, [Line(qty: 3m, id: 1)], RequestNo))
            .Should().NotThrow("an unordered line may go");
        foreach (var lines in new PurchaseRequestLineInput[][]
        {
            [Line(Freight, id: 2)],
            [Line(qty: 2m, id: 1)],
            [Line(Freight, qty: 3m, id: 1)],
        })
        {
            FluentActions.Invoking(() => PurchaseRequestRules.EnsureLineChanges(stored, lines, RequestNo)).Should().Throw<DomainException>()
                .Which.Args.Should().Equal(RequestNo);
        }
    }

    [Fact, Trait("Id", "MM-UT-556"), Trait("Rule", "MM-BR-556")]
    public void AClosedRequestOrOneWithOrderedLines_IsNotChangedOrDeleted()
    {
        var unordered = new[] { new PurchaseRequestStoredLine(1, 1, Bolt, 0m) };
        var ordered = new[] { new PurchaseRequestStoredLine(1, 1, Bolt, 1m) };

        FluentActions.Invoking(() => PurchaseRequestRules.EnsureDeletable(PurchaseRequestStatus.Open, unordered, RequestNo)).Should().NotThrow();
        foreach (var act in new Action[]
        {
            () => PurchaseRequestRules.EnsureChangeable(PurchaseRequestStatus.Closed, RequestNo),
            () => PurchaseRequestRules.EnsureDeletable(PurchaseRequestStatus.Closed, unordered, RequestNo),
            () => PurchaseRequestRules.EnsureDeletable(PurchaseRequestStatus.Ordered, ordered, RequestNo),
        })
        {
            act.Should().Throw<DomainException>().Which.Code.Should().Be(PurchaseRequestRules.ChangeCode);
        }
    }

    [Fact, Trait("Id", "BC-UT-432"), Trait("Rule", "BC-BR-432")]
    public void FieldPolicyArea_KeysTheLineGridColumns()
    {
        var policy = FieldPolicy.Merge(
            "Mm.PurchaseRequest", null,
            new Dictionary<string, FieldPolicyEntry> { ["Mm.PurchaseRequest.Line.VendorId"] = new(FieldState.Required, null, null) });

        var lines = policy.Area("Line");

        lines.ScreenCode.Should().Be("Mm.PurchaseRequest.Line");
        lines.Get("Mm.PurchaseRequest.Line.VendorId").State.Should().Be(FieldState.Required);
        lines.Fields.Select(f => f.FieldKey).Should().BeEquivalentTo(
            "Mm.PurchaseRequest.Line.ItemId", "Mm.PurchaseRequest.Line.Qty", "Mm.PurchaseRequest.Line.WarehouseId",
            "Mm.PurchaseRequest.Line.VendorId", "Mm.PurchaseRequest.Line.OrderedQty");
        FieldCatalog.Find("Mm.PurchaseRequest.NeedDt")!.IsRequiredBusinessField.Should().BeTrue();
        FieldCatalog.Find("Mm.PurchaseRequest.Line.VendorId")!.IsRequiredBusinessField.Should().BeFalse();
    }

    // Second order line takes from request line 2 of the request
    private static PurchaseRequestImport Import(
        string status = PurchaseRequestStatus.Open, long? requestVendor = null, long[]? items = null, decimal qty = 1m,
        decimal orderedElsewhere = 0m, decimal linkedBefore = 0m) =>
        new(2, RequestNo, 2, status, requestVendor, Bolt, 5m, orderedElsewhere, linkedBefore, Vendor, items ?? [Bolt], qty);
}
