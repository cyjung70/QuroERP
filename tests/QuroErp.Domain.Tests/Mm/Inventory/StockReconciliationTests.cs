using FluentAssertions;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Tests.Mm.Inventory;

/// <summary>Stock reconciliation rows (MM-UC-019, MM-BR-605) and the month close check (MM-BR-408).</summary>
public class StockReconciliationTests
{
    private static readonly StockReconciliationBalance[] Balances =
    [
        new(1, "NUT", "Nut", 20, "SUB", 4m, 4m),
        new(1, "NUT", "Nut", 10, "MAIN", 7m, 5m),
        new(2, "BOLT", "Bolt", 10, "MAIN", 3m, 3m),
    ];

    private static readonly StockReconciliationItem[] Items =
    [
        new(1, "NUT", "Nut", 11m, 11m),
        new(2, "BOLT", "Bolt", 5m, 3m),
    ];

    [Fact, Trait("Id", "MM-UT-605"), Trait("Id", "MM-UC-019-T01"), Trait("Rule", "MM-BR-605")]
    public void Build_WhenEveryBalanceMatches_HasNoDifferences()
    {
        StockReconciliationBalance[] balances = [new(2, "BOLT", "Bolt", 10, "MAIN", 3m, 3m)];
        StockReconciliationItem[] items = [new(2, "BOLT", "Bolt", 3m, 3m)];

        StockReconciliationRules.Build(balances, items, onlyDifferences: true).Should().BeEmpty();
        StockReconciliationRules.Build(balances, items, onlyDifferences: false).Should().OnlyContain(r => !r.HasDifference)
            .And.HaveCount(2);
    }

    [Fact, Trait("Id", "MM-UT-605"), Trait("Id", "MM-UC-019-T02"), Trait("Id", "MM-UC-019-T03"), Trait("Rule", "MM-BR-605")]
    public void Build_OnlyDifferences_ShowsTheWarehouseAndItemRowsThatDiffer()
    {
        var rows = StockReconciliationRules.Build(Balances, Items, onlyDifferences: true);

        rows.Select(r => (r.Kind, r.ItemCd, r.WarehouseCode, r.OnhandQty, r.LedgerQty, r.DiffQty)).Should().Equal(
            (StockReconciliationRules.ItemKind, "BOLT", (string?)null, 5m, 3m, 2m),
            (StockReconciliationRules.WarehouseKind, "NUT", "MAIN", 7m, 5m, 2m));
    }

    [Fact, Trait("Id", "MM-UT-605"), Trait("Rule", "MM-BR-605")]
    public void Build_AllRows_AreByItemCode_WarehouseRowsByCode_ThenTheItemRow()
    {
        var rows = StockReconciliationRules.Build(Balances, Items, onlyDifferences: false);

        rows.Select(r => $"{r.ItemCd} {r.Kind} {r.WarehouseCode}".TrimEnd()).Should().Equal(
            "BOLT WAREHOUSE MAIN", "BOLT ITEM", "NUT WAREHOUSE MAIN", "NUT WAREHOUSE SUB", "NUT ITEM");
        rows.Single(r => r.Kind == StockReconciliationRules.ItemKind && r.ItemCd == "NUT").WarehouseId.Should().BeNull();
    }

    [Fact, Trait("Id", "MM-UT-408"), Trait("Rule", "MM-BR-408")]
    public void CloseBlockers_AreTheRowsWithADifference_AndNoneWhenAllMatch()
    {
        StockReconciliationRules.CloseBlockers(Balances, Items).Select(r => (r.ItemCd, r.WarehouseCode, r.OnhandQty, r.LedgerQty))
            .Should().Equal(("BOLT", (string?)null, 5m, 3m), ("NUT", "MAIN", 7m, 5m));
        StockReconciliationRules.CloseBlockers([Balances[0]], [Items[0]]).Should().BeEmpty();
    }
}
