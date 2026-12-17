using FluentAssertions;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Domain.Bc.Tax;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Shipments;
using QuroErp.Validation;

namespace QuroErp.Domain.Tests.Sd.Shipments;

/// <summary>Shipment checks, status and the SHIP_AND_BILL invoice amounts (SD-UC-051, docs/business-rules/SD/shipment.md).</summary>
public class ShipmentRulesTests
{
    private const string ShipAndBill = "SHIP_AND_BILL";
    private const string ShipThenBill = "SHIP_THEN_BILL";
    private const string BillThenShip = "BILL_THEN_SHIP";
    private const long Customer = 7;
    private const long Item = 1;
    private const long Main = 100;
    private const long Consignment = 900;
    private const long Vat10 = 10;
    private const long NoTax = 11;

    private static readonly IAmountRounder Rounder = new AmountRounder([new Currency("USD", 2)]);
    private static readonly IReadOnlySet<long> Items = new HashSet<long> { Item };
    private static readonly IReadOnlySet<long> Warehouses = new HashSet<long> { Main, Consignment };
    private static readonly IReadOnlySet<long> TaxCodes = new HashSet<long> { Vat10, NoTax };

    private static readonly IDecimalPolicy Decimals = new DecimalPolicy(
        "US",
        [new DecimalSetting(DecimalModule.Sd, 0, RoundingMode.HalfUp)],
        [new CountryDecimal("US", DecimalModule.Sd, 2), new CountryDecimal("KR", DecimalModule.Sd, 0)],
        new Dictionary<string, string?> { ["USD"] = "US", ["KRW"] = "KR" });

    private static readonly ShipmentOrderLine OrderLine = new(
        50, 5, "SO2611000001", 1, Customer, ShipAndBill, "USD", 1m, Item, "Bolt", 10m, 4m, 100m, "A", -10m, Vat10);

    private static readonly ShipmentInvoiceLine InvoiceLine = new(
        60, 6, "DN0000001", 1, Customer, "OP", BillThenShip, "USD", 1m, Item, "Bolt", 10m, 3m, 2m, 90m, null, 0m, NoTax, 51);

    [Theory, Trait("Id", "BC-UT-683")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void CheckHeader_EmptyShipZipCode_IsRequiredCellErrorOnTheHeader(string? zip)
    {
        var errors = ShipmentRules.CheckHeader(zip);

        errors.Errors.Should().ContainSingle().Which.Should().Be(new ValidationError(0, "shipZipCode", "Validation.Required"));
    }

    [Fact, Trait("Id", "BC-UT-683")]
    public void CheckHeader_WithShipZipCode_HasNoError() => ShipmentRules.CheckHeader("75001").IsValid.Should().BeTrue();

    [Theory, Trait("Id", "SD-UT-161")]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(1, 0)]
    public void QtyNotAboveZeroOrPriceZero_IsSdE161WithTheLineNumber(decimal qty, decimal price)
    {
        var act = () => Lines(ShipAndBill, Direct(qty: 1m), Direct(qty: qty, price: price));

        var error = act.Should().Throw<DomainException>().Which;
        (error.Code, error.Args.Single()).Should().Be(("SD-E-161", (object)4), "new lines are numbered after the saved ones");
    }

    [Fact, Trait("Id", "SD-UT-161"), Trait("Id", "SD-UT-173")]
    public void DirectLines_KeepTheirPriceAndTaxCode_WithoutDiscount_AndAreBilledUnlessShipThenBill()
    {
        var billed = Lines(ShipAndBill, Direct(qty: 2m, price: -5m));
        var unbilled = Lines(ShipThenBill, Direct(qty: 2m));

        billed.Single().Should().Be(new ShipmentLine(3, Item, null, Main, 2m, -5m, null, 0m, NoTax, null, null, 2m, null, null));
        unbilled.Single().BilledQty.Should().Be(0m);
    }

    [Fact, Trait("Id", "SD-UT-167"), Trait("Id", "SD-UT-172")]
    public void OrderLines_TakeThePriceDiscountAndTaxCodeOfTheOrderLine()
    {
        var line = Lines(ShipAndBill, Direct(qty: 3m, price: 1m) with { SalesOrderLineId = OrderLine.Id, TaxCodeId = NoTax }).Single();

        (line.ShipPrc, line.DcCd, line.DcRate, line.TaxCodeId, line.SalesOrderLineId, line.BilledQty).Should().Be((100m, "A", -10m, Vat10, (long?)50, 3m));
    }

    [Fact, Trait("Id", "SD-UT-175"), Trait("Id", "SD-UT-176")]
    public void InvoiceLines_ShipFromTheConsignmentWarehouse_WithTheInvoicePrice_AndAreBilled()
    {
        var line = Lines(BillThenShip, Direct(qty: 4m) with { SalesInvoiceLineId = InvoiceLine.Id, WarehouseId = Main }).Single();

        (line.WarehouseId, line.ShipPrc, line.TaxCodeId, line.SalesInvoiceLineId, line.SalesOrderLineId, line.BilledQty)
            .Should().Be((Consignment, 90m, NoTax, (long?)60, (long?)51, 4m));
    }

    [Fact]
    public void ASourceLineOfAnotherCustomer_ItemNotFound_WarehouseNotInUse_AndNoTaxCode_AreRefused()
    {
        var other = new Dictionary<long, ShipmentOrderLine> { [OrderLine.Id] = OrderLine with { CustomerId = 8 } };
        var customer = () => ShipmentRules.Lines(
            [Direct() with { SalesOrderLineId = OrderLine.Id }], 1, ShipAndBill, Customer, other, Invoices(), Items, Warehouses, TaxCodes, Consignment, "USD", Decimals);
        var item = () => Lines(ShipAndBill, Direct() with { ItemId = 99 });
        var warehouse = () => Lines(ShipAndBill, Direct() with { WarehouseId = 5 });
        var tax = () => Lines(ShipAndBill, Direct() with { TaxCodeId = 0 });

        customer.Should().Throw<DomainException>().Which.Code.Should().Be("Common-E-006");
        item.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-004");
        warehouse.Should().Throw<DomainException>().Which.Args.Should().Equal(5L);
        tax.Should().Throw<DomainException>().Which.Code.Should().Be("Common-E-005");
    }

    [Fact, Trait("Id", "SD-UT-162")]
    public void OrderLineQty_IsLimitedToWhatIsLeft_AfterTheDeletedLinesGiveTheirQtyBack()
    {
        var added = Lines(ShipAndBill, Direct(qty: 4m) with { SalesOrderLineId = OrderLine.Id }, Direct(qty: 3m) with { SalesOrderLineId = OrderLine.Id });
        var deleted = Stored(1, 1m) with { SalesOrderLineId = OrderLine.Id };

        var over = () => ShipmentRules.EnsureRemaining(added, [], Orders());
        var fits = () => ShipmentRules.EnsureRemaining(added, [deleted], Orders());

        over.Should().Throw<DomainException>().Which.Args.Should().Equal("SO2611000001", 1, 6m);
        fits.Should().NotThrow();
    }

    [Fact, Trait("Id", "SD-UT-175"), Trait("Id", "SD-UT-143")]
    public void InvoiceLineQty_IsLimitedToTheUnshippedQty_OfABillThenShipInvoiceThatIsNotVoid()
    {
        var added = Lines(BillThenShip, Direct(qty: 6m) with { SalesInvoiceLineId = InvoiceLine.Id });

        var over = () => ShipmentRules.EnsureUnshipped(added, [], Invoices(), ShipmentStatus.Void);
        var fits = () => ShipmentRules.EnsureUnshipped(added, [Stored(1, 1m) with { SalesInvoiceLineId = InvoiceLine.Id }], Invoices(), ShipmentStatus.Void);
        var voided = () => ShipmentRules.EnsureUnshipped(
            added.Take(0), [], Invoices(InvoiceLine with { Status = ShipmentStatus.Void }), ShipmentStatus.Void);
        var voidedLine = () => ShipmentRules.EnsureUnshipped(
            Lines(BillThenShip, Direct(qty: 1m) with { SalesInvoiceLineId = InvoiceLine.Id }), [],
            Invoices(InvoiceLine with { Status = ShipmentStatus.Void }), ShipmentStatus.Void);

        InvoiceLine.UnshippedQty.Should().Be(5m);
        over.Should().Throw<DomainException>().Which.Args.Should().Equal("DN0000001", 1, 5m);
        fits.Should().NotThrow();
        voided.Should().NotThrow();
        voidedLine.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-175");
    }

    [Theory, Trait("Id", "SD-UT-174")]
    [InlineData(null, false, true, ShipThenBill, ShipThenBill)]
    [InlineData(null, false, true, BillThenShip, ShipAndBill)]
    [InlineData(null, true, false, ShipAndBill, BillThenShip)]
    [InlineData(ShipThenBill, false, true, ShipAndBill, ShipThenBill)]
    public void BillingFlow_IsTheCustomersForDirectLines_BillThenShipForInvoiceLines_AndStaysOnceSaved(
        string? stored, bool invoiceLines, bool directLines, string customerFlow, string expected) =>
        ShipmentRules.BillingFlowOf(stored, [], invoiceLines, directLines, customerFlow).Should().Be(expected);

    [Fact, Trait("Id", "SD-UT-174")]
    public void BillingFlow_IsTheOrders_AndABillThenShipOrderLineIsRefused()
    {
        var flow = ShipmentRules.BillingFlowOf(null, [OrderLine with { BillingFlow = ShipThenBill }], false, true, ShipAndBill);
        var billFirst = () => ShipmentRules.BillingFlowOf(null, [OrderLine with { BillingFlow = BillThenShip }], false, false, ShipAndBill);
        var mixedFlows = () => ShipmentRules.BillingFlowOf(ShipAndBill, [OrderLine with { BillingFlow = ShipThenBill }], false, false, ShipAndBill);

        flow.Should().Be(ShipThenBill);
        billFirst.Should().Throw<DomainException>().Which.Args.Should().Equal("SO2611000001");
        mixedFlows.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-035");
    }

    [Theory, Trait("Id", "SD-UT-175")]
    [InlineData(null, true, true)]
    [InlineData(BillThenShip, false, true)]
    [InlineData(ShipAndBill, true, false)]
    public void InvoiceLines_DoNotMixWithOtherLines(string? stored, bool invoiceLines, bool directLines)
    {
        var act = () => ShipmentRules.BillingFlowOf(stored, [], invoiceLines, directLines, ShipAndBill);

        act.Should().Throw<DomainException>().Which.Code.Should().Be("SD-E-175");
    }

    [Fact, Trait("Id", "SD-UT-170")]
    public void SourceCurrencies_MustBeTheShipmentCurrency()
    {
        var act = () => ShipmentRules.EnsureCurrency("USD", ["USD", "EUR"]);

        act.Should().Throw<DomainException>().Which.Args.Should().Equal("USD", "EUR");
        ShipmentRules.EnsureCurrency("USD", ["USD"]);
    }

    [Fact, Trait("Id", "SD-UT-171")]
    public void ASavedLine_CannotChange()
    {
        var stored = Stored(2, 3m);
        var same = new ShipmentLineInput(stored.Id, Item, null, Main, 3m, 100m, Vat10, null, null, null, null);

        ShipmentRules.EnsureUnchanged(stored, same);
        var act = () => ShipmentRules.EnsureUnchanged(stored, same with { ShipQty = 4m });

        act.Should().Throw<DomainException>().Which.Args.Should().Equal(2);
    }

    [Fact, Trait("Id", "SD-UT-168"), Trait("Id", "SD-UT-177")]
    public void ABilledLine_BlocksOnlyUnderShipThenBill()
    {
        var lines = new[] { Stored(1, 3m), Stored(2, 3m) with { BilledQty = 1m } };

        var act = () => ShipmentRules.EnsureNotBilled(ShipThenBill, "SH0000001", lines);

        act.Should().Throw<DomainException>().Which.Args.Should().Equal("SH0000001", 2);
        ShipmentRules.EnsureNotBilled(BillThenShip, "SH0000001", lines);
        ShipmentRules.EnsureNotBilled(ShipAndBill, "SH0000001", lines);
    }

    [Fact, Trait("Id", "SD-UT-104"), Trait("Id", "SD-UT-167")]
    public void APaidInvoice_IsSdE104()
    {
        var act = () => ShipmentRules.EnsureInvoiceOpen("DN0000001", 100m, 40m);

        act.Should().Throw<DomainException>().Which.Args.Should().Equal("DN0000001");
        ShipmentRules.EnsureInvoiceOpen("DN0000001", 100m, 100m);
    }

    [Fact, Trait("Id", "SD-UT-163"), Trait("Id", "SD-UT-114")]
    public void AZeroCost_IsSdE114WithTheItemCode()
    {
        var act = () => ShipmentRules.EnsureCost(0m, "BOLT");

        act.Should().Throw<DomainException>().Which.Args.Should().Equal("BOLT");
        ShipmentRules.EnsureCost(12.5m, "BOLT");
    }

    [Theory, Trait("Id", "SD-UT-166")]
    [InlineData(0, 0, "OP")]
    [InlineData(1, 0, "PB")]
    [InlineData(3, 1, "PB")]
    [InlineData(3, 2, "BL")]
    public void Status_FollowsTheBilledQty(decimal firstBilled, decimal secondBilled, string expected)
    {
        ShipmentStatus.FromBilling([(3m, firstBilled), (2m, secondBilled)]).Should().Be(expected);
        ShipmentStatus.FromBilling([]).Should().Be("OP");
    }

    [Fact, Trait("Id", "SD-UT-167"), Trait("Id", "SD-UT-109"), Trait("Id", "SD-UT-132")]
    public void TheInvoice_HasLineAmountsWithDiscount_TaxAtTheRate_AndTotalInBaseCurrency()
    {
        var rates = new Dictionary<long, TaxCodeRate> { [Vat10] = new(Vat10, 10m), [NoTax] = new(NoTax, 0m) };

        var (lines, totals) = ShipmentInvoice.Calculate(
            [new(1, 4m, 100m, -10m, Vat10), new(2, 2m, 120m, 0m, NoTax)], "USD", 1m, rates, new("USD", TaxCalcMode.Document), Rounder);

        lines.Should().Equal(new ShipmentInvoiceLineAmounts(1, 360m, 360m, 36m), new ShipmentInvoiceLineAmounts(2, 240m, 240m, 0m));
        totals.Should().Be(new ShipmentInvoiceTotals(600m, 36m, 636m, 636m));
    }

    [Theory, Trait("Id", "BC-UT-423"), Trait("Rule", "BC-BR-423"), Trait("Rule", "BC-BR-429")]
    [InlineData("USD", 1.5, 100, "shipQty", 0)]
    [InlineData("USD", 1, 12.345, "shipPrc", 2)]
    [InlineData("KRW", 1, 100.5, "shipPrc", 0)]
    public void TooManyDecimals_AreRefused_ByTheDocumentCurrency(string currency, double qty, double price, string field, int allowed)
    {
        var act = () => ShipmentRules.Lines(
            [Direct((decimal)qty, (decimal)price)], 1, ShipAndBill, Customer, Orders(), Invoices(), Items, Warehouses, TaxCodes, Consignment, currency, Decimals);

        var error = act.Should().Throw<DomainException>().Which;
        error.Code.Should().Be("BC-E-423");
        error.Args.Should().Equal(field, allowed);
    }

    [Fact, Trait("Id", "BC-UT-423"), Trait("Rule", "BC-BR-423")]
    public void AnImportedLine_KeepsItsSourcePrice_ButItsQtyIsChecked()
    {
        var oldOrder = new Dictionary<long, ShipmentOrderLine> { [OrderLine.Id] = OrderLine with { SoPrc = 12.345m } };
        var imported = Direct() with { SalesOrderLineId = OrderLine.Id };

        ShipmentRules.Lines([imported], 1, ShipAndBill, Customer, oldOrder, Invoices(), Items, Warehouses, TaxCodes, Consignment, "USD", Decimals)
            .Should().ContainSingle().Which.ShipPrc.Should().Be(12.345m);

        var act = () => ShipmentRules.Lines(
            [imported with { ShipQty = 1.5m }], 1, ShipAndBill, Customer, oldOrder, Invoices(), Items, Warehouses, TaxCodes, Consignment, "USD", Decimals);
        act.Should().Throw<DomainException>().Which.Args.Should().Equal("shipQty", 0);
    }

    [Fact, Trait("Id", "MM-UT-913"), Trait("Rule", "MM-BR-913")]
    public void APalletLine_TakesThePalletsWarehouseLocationAndLot_WhateverTheRequestSays()
    {
        var pallets = Pallets(Pallet());
        var onPallet = Direct(qty: 7m) with { PalletId = 77, WarehouseId = Consignment, LocationId = 1, LotId = 2, LotNo = "OTHER" };
        var plain = Direct();

        var lines = ShipmentRules.WithPallets([onPallet, plain], pallets);

        lines[0].Should().Be(onPallet with { WarehouseId = Main, LocationId = 21, LotId = 31, LotNo = null });
        lines[1].Should().Be(plain);
        ShipmentRules.WithPallets([Direct() with { PalletId = 99 }], pallets).Single().PalletId.Should().Be(99, "EnsurePallets refuses it");
    }

    [Fact, Trait("Id", "MM-UT-913"), Trait("Rule", "MM-BR-913")]
    public void APalletLine_ShipsTheWholeActivePallet()
    {
        var lines = Lines(ShipAndBill, ShipmentRules.WithPallets([Direct(qty: 7m) with { PalletId = 77 }], Pallets(Pallet())).ToArray());

        lines.Single().Should().Match<ShipmentLine>(l => l.PalletId == 77 && l.LocationId == 21 && l.LotId == 31);
        ShipmentRules.EnsurePallets(lines, Pallets(Pallet()));
    }

    [Theory, Trait("Id", "MM-UT-913"), Trait("Rule", "MM-BR-913")]
    [InlineData("CLOSED", Item, Main, 7)]
    [InlineData("ACTIVE", 2, Main, 7)]
    [InlineData("ACTIVE", Item, Consignment, 7)]
    [InlineData("ACTIVE", Item, Main, 6)]
    public void APalletThatIsNotShippedWhole_IsMmE913WithTheLineAndPallet(string status, long item, long warehouse, decimal qty)
    {
        var pallet = Pallet() with { Status = status, ItemId = item, WarehouseId = warehouse, Qty = qty };
        var lines = Lines(ShipAndBill, Direct(qty: 7m) with { PalletId = 77 });

        var act = () => ShipmentRules.EnsurePallets(lines, Pallets(pallet));

        var error = act.Should().Throw<DomainException>().Which;
        (error.Code, error.Args[0], error.Args[1]).Should().Be(("MM-E-913", (object)3, (object)"P0001"));
    }

    [Fact, Trait("Id", "MM-UT-913"), Trait("Rule", "MM-BR-913")]
    public void OnePallet_GoesOnOneLineOnly_AndAMissingPalletIsNamedByItsId()
    {
        var twice = Lines(ShipAndBill, Direct(qty: 7m) with { PalletId = 77 }, Direct(qty: 7m) with { PalletId = 77 });

        var act = () => ShipmentRules.EnsurePallets(twice, Pallets(Pallet()));
        act.Should().Throw<DomainException>().Which.Args.Should().Equal(4, "P0001");

        var missing = () => ShipmentRules.EnsurePallets(Lines(ShipAndBill, Direct(qty: 7m) with { PalletId = 99 }), Pallets(Pallet()));
        missing.Should().Throw<DomainException>().Which.Args.Should().Equal(3, 99L);
    }

    [Fact, Trait("Id", "SD-UT-171"), Trait("Rule", "MM-BR-913")]
    public void ASavedLine_KeepsItsLocationAndPallet()
    {
        var stored = Stored(2, 3m) with { LocationId = 21, PalletId = 77 };
        var same = new ShipmentLineInput(stored.Id, Item, null, Main, 3m, 100m, Vat10, null, null, null, null, 21, 77);

        ShipmentRules.EnsureUnchanged(stored, same);
        var otherLocation = () => ShipmentRules.EnsureUnchanged(stored, same with { LocationId = 22 });
        var otherPallet = () => ShipmentRules.EnsureUnchanged(stored, same with { PalletId = 78 });

        otherLocation.Should().Throw<DomainException>().Which.Args.Should().Equal(2);
        otherPallet.Should().Throw<DomainException>().Which.Args.Should().Equal(2);
    }

    private static ShipmentPallet Pallet() => new(77, "P0001", Item, 31, Main, 21, 7m, ShipmentPallet.Active);

    private static Dictionary<long, ShipmentPallet> Pallets(params ShipmentPallet[] pallets) => pallets.ToDictionary(p => p.Id);

    private static IReadOnlyList<ShipmentLine> Lines(string billingFlow, params ShipmentLineInput[] added) =>
        ShipmentRules.Lines(added, 3, billingFlow, Customer, Orders(), Invoices(), Items, Warehouses, TaxCodes, Consignment, "USD", Decimals);

    private static ShipmentLineInput Direct(decimal qty = 1m, decimal price = 100m) =>
        new(null, Item, null, Main, qty, price, NoTax, null, null, null, null);

    private static StoredShipmentLine Stored(int seq, decimal qty) =>
        new(seq * 10, seq, Item, null, Main, qty, 100m, null, 0m, Vat10, null, 0m, null, null);

    private static Dictionary<long, ShipmentOrderLine> Orders() => new() { [OrderLine.Id] = OrderLine };

    private static Dictionary<long, ShipmentInvoiceLine> Invoices(ShipmentInvoiceLine? line = null) =>
        new() { [InvoiceLine.Id] = line ?? InvoiceLine };

    [Fact, Trait("Id", "BC-UT-604"), Trait("Rule", "BC-BR-604")]
    public void Draft_TakesAnEmptyQuantityAndPrice_AndBillsNothing()
    {
        var lines = ShipmentRules.Lines(
            [Direct(qty: 0m, price: 0m), Direct()], 3, ShipAndBill, Customer, Orders(), Invoices(), Items, Warehouses, TaxCodes, Consignment,
            "USD", Decimals, draft: true);

        lines.Select(l => l.BilledQty).Should().Equal(0m, 0m);
        Lines(ShipAndBill, Direct()).Single().BilledQty.Should().Be(1m);
        var confirm = () => Lines(ShipAndBill, Direct(qty: 0m, price: 0m));
        confirm.Should().Throw<DomainException>().Which.Code.Should().Be(ShipmentRules.QtyPriceCode);
    }
}
