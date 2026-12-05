namespace QuroErp.Application.Common.Posting;

/// <summary>
/// The event_type names of posting events (posting-events.md "이벤트"). An edit or delete writes the reversal of what was posted
/// and then the new event; nothing already written changes. PaymentReversed and ReceiptReversed take back a payment or receipt
/// that is edited or deleted, like the other reversals (TASK-CORE-084).
/// </summary>
public static class PostingEventTypes
{
    public const string GoodsReceiptPosted = "GoodsReceiptPosted";
    public const string GoodsReceiptReversed = "GoodsReceiptReversed";
    public const string GoodsIssuePosted = "GoodsIssuePosted";
    public const string GoodsIssueReversed = "GoodsIssueReversed";
    public const string StockTransferPosted = "StockTransferPosted";
    public const string StockTransferReversed = "StockTransferReversed";
    public const string SupplierInvoicePosted = "SupplierInvoicePosted";
    public const string SupplierInvoiceReversed = "SupplierInvoiceReversed";
    public const string SalesInvoicePosted = "SalesInvoicePosted";
    public const string SalesInvoiceVoided = "SalesInvoiceVoided";
    public const string PaymentPosted = "PaymentPosted";
    public const string PaymentReversed = "PaymentReversed";
    public const string ReceiptPosted = "ReceiptPosted";
    public const string ReceiptReversed = "ReceiptReversed";
    public const string ClearingPosted = "ClearingPosted";
    public const string ClearingReversed = "ClearingReversed";
    public const string InventoryAdjusted = "InventoryAdjusted";
    public const string MonthClosed = "MonthClosed";
    public const string MonthReopened = "MonthReopened";
}
