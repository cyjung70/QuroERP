namespace QuroErp.Domain.Mm.Reports;

/// <summary>
/// A document of a vendor as stored: what the vendor transaction report reads (MM-BR-976). Amount is the stored total; a Debit
/// Memo (type VR) may be stored negative or positive.
/// </summary>
public sealed record VendorTransaction(
    string TransType, long DocumentId, string TransNo, DateOnly TransDt, decimal Amount, string CurrencyCode);

/// <summary>The document types of the vendor transaction report (MM-BR-976).</summary>
public static class VendorTransactionType
{
    /// <summary>Purchase order (not cancelled).</summary>
    public const string PurchaseOrder = "PO";

    /// <summary>Goods receipt of items (not void, no expense receipt).</summary>
    public const string GoodsReceipt = "GR";

    /// <summary>Supplier invoice (type INV, not void).</summary>
    public const string SupplierInvoice = "SI";

    /// <summary>Vendor return: a Debit Memo (supplier invoice type DM, not void), shown negative.</summary>
    public const string VendorReturn = "VR";

    /// <summary>Payment.</summary>
    public const string Payment = "PY";

    /// <summary>Every type, in the order of the business flow.</summary>
    public static IReadOnlyList<string> All { get; } = [PurchaseOrder, GoodsReceipt, SupplierInvoice, VendorReturn, Payment];
}

/// <summary>Vendor transaction report (MM-BR-976).</summary>
public static class VendorTransactionReport
{
    /// <summary>Days before the end date where the default period starts (MM-BR-976).</summary>
    public const int DefaultDays = 120;

    /// <summary>
    /// MM-BR-976: the document date period, both days included. Without dates it is 120 days ago to today; a missing start is 120
    /// days before the end, a missing end is today.
    /// </summary>
    public static (DateOnly From, DateOnly To) Period(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var end = to ?? today;
        return (from ?? end.AddDays(-DefaultDays), end);
    }

    /// <summary>
    /// MM-BR-976: the documents by date, latest first; on one date in the order of the business flow (purchase order, goods
    /// receipt, supplier invoice, vendor return, payment), then by number, latest first. A Debit Memo is negative under the vendor
    /// return type; every other amount is as stored.
    /// </summary>
    public static IReadOnlyList<VendorTransaction> Order(IEnumerable<VendorTransaction> documents) =>
    [
        .. documents
            .Select(d => d.TransType == VendorTransactionType.VendorReturn ? d with { Amount = -Math.Abs(d.Amount) } : d)
            .OrderByDescending(d => d.TransDt)
            .ThenBy(d => Rank(d.TransType))
            .ThenByDescending(d => d.TransNo, StringComparer.Ordinal)
            .ThenByDescending(d => d.DocumentId),
    ];

    private static int Rank(string type)
    {
        for (var i = 0; i < VendorTransactionType.All.Count; i++)
        {
            if (VendorTransactionType.All[i] == type)
            {
                return i;
            }
        }
        return VendorTransactionType.All.Count;
    }
}
