namespace QuroErp.Application.Common.Posting;

/// <summary>
/// The txItem codes of posting event lines (posting-events.md 5.1, Major POSTING_TX_ITEM). With the event_type they tell an
/// accounting edition which account a line goes to.
/// </summary>
public static class PostingTxItems
{
    public const string MajorCode = "POSTING_TX_ITEM";

    /// <summary>Item amount (supply amount).</summary>
    public const string Goods = "GOODS";

    /// <summary>Item amount of a service item.</summary>
    public const string Service = "SERVICE";

    /// <summary>Tax amount: one line per tax code.</summary>
    public const string Tax = "TAX";

    public const string Freight = "FREIGHT";

    public const string Discount = "DISCOUNT";

    /// <summary>Receipt or payment discount.</summary>
    public const string CashDiscount = "CASH_DISCOUNT";

    /// <summary>Clearing exchange difference (base currency).</summary>
    public const string FxDiff = "FX_DIFF";

    /// <summary>Stock movement amount, and the month total average adjustment of an inventory month closing.</summary>
    public const string Stock = "STOCK";

    /// <summary>Amount received or paid (cash and bank side).</summary>
    public const string Settlement = "SETTLEMENT";

    public static IReadOnlyList<string> All { get; } =
        [Goods, Service, Tax, Freight, Discount, CashDiscount, FxDiff, Stock, Settlement];
}
