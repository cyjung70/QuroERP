namespace QuroErp.Domain.Mm.Inventory;

/// <summary>
/// An item of the inventory aging report (MM-BR-655): its balance at the report date (MM-BR-604) in the chosen warehouse or in all
/// warehouses, and the date of its last delivery up to the report date, reversed deliveries left out.
/// </summary>
/// <param name="LastIssueDt">The last DN date on or before the report date, or null when the item has none.</param>
public sealed record InventoryAgingItem(
    long ItemId, string ItemCd, string? ItemName, string? ItemClass, decimal Qty, DateOnly? LastIssueDt);

/// <summary>A row of the inventory aging report: an item class (summary) or an item (detail, MM-BR-656), the qty per term 1 to 6.</summary>
public sealed record InventoryAgingRow(
    string? ItemClass, long? ItemId, string? ItemCd, string? ItemName, decimal Term1Qty, decimal Term2Qty, decimal Term3Qty,
    decimal Term4Qty, decimal Term5Qty, decimal Term6Qty)
{
    public IReadOnlyList<decimal> Terms => [Term1Qty, Term2Qty, Term3Qty, Term4Qty, Term5Qty, Term6Qty];

    public bool IsEmpty() => Terms.All(q => q == 0);
}

/// <summary>Inventory aging (MM-UC-012, MM-UC-013): the term of each item and the rows by item class or by item.</summary>
public static class InventoryAgingRules
{
    /// <summary>The term days when none are given (MM-BR-655).</summary>
    public const int DefaultTerms = 15;

    /// <summary>The number of terms: five of N days, then over 5N or never issued (MM-BR-655).</summary>
    public const int TermCount = 6;

    /// <summary>MM-E-655: the term days are less than 1. Arg: the least value.</summary>
    public const string TermsCode = "MM-E-655";

    /// <summary>A required condition is missing. Arg: its name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>
    /// MM-BR-655: elapsed days = report date − last issue date. Terms 1 to 5 are N days each (elapsed ≤ 0 is term 1); term 6 is over
    /// 5N or no issue at all.
    /// </summary>
    public static int TermOf(DateOnly reportDate, DateOnly? lastIssueDt, int terms)
    {
        if (lastIssueDt is not { } issued)
        {
            return TermCount;
        }
        long elapsed = reportDate.DayNumber - issued.DayNumber;
        if (elapsed <= 0)
        {
            return 1;
        }
        var term = (elapsed - 1) / terms + 1;
        return term >= TermCount ? TermCount : (int)term;
    }

    /// <summary>One row per item (detail, by item code) or per item class (summary, by class); rows with only zeros left out.</summary>
    public static IReadOnlyList<InventoryAgingRow> Build(IEnumerable<InventoryAgingItem> items, DateOnly reportDate, int terms, bool detail)
    {
        var itemRows = items.Select(item =>
        {
            var qty = new decimal[TermCount];
            qty[TermOf(reportDate, item.LastIssueDt, terms) - 1] = item.Qty;
            return new InventoryAgingRow(item.ItemClass, item.ItemId, item.ItemCd, item.ItemName, qty[0], qty[1], qty[2], qty[3], qty[4], qty[5]);
        }).ToList();

        if (detail)
        {
            return [.. itemRows.Where(r => !r.IsEmpty()).OrderBy(r => r.ItemCd, StringComparer.Ordinal)];
        }
        return
        [
            .. itemRows.GroupBy(r => r.ItemClass ?? string.Empty)
                .Select(g => new InventoryAgingRow(
                    g.First().ItemClass, null, null, null, g.Sum(r => r.Term1Qty), g.Sum(r => r.Term2Qty), g.Sum(r => r.Term3Qty),
                    g.Sum(r => r.Term4Qty), g.Sum(r => r.Term5Qty), g.Sum(r => r.Term6Qty)))
                .Where(r => !r.IsEmpty())
                .OrderBy(r => r.ItemClass ?? string.Empty, StringComparer.Ordinal),
        ];
    }
}
