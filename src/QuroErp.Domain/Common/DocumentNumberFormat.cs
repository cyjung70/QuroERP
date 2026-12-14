using System.Globalization;

namespace QuroErp.Domain.Common;

/// <summary>
/// How a document type is numbered (SD-BR-006): prefix + yymm of the document date + a sequence that restarts
/// every month, or prefix + one sequence that never restarts. sys_document_number keeps one counter per
/// (<see cref="Prefix"/>, <see cref="Period"/>).
/// </summary>
public sealed record DocumentNumberFormat(string Prefix, int Digits, bool RestartsMonthly)
{
    /// <summary>The sequence has no more digits. Numbers are never reused (SD-BR-006).</summary>
    public const string Exhausted = "SD-E-006";

    /// <summary>SD-BR-006: SO + yymm + 6 digits. Migrated orders keep their 5-digit numbers and the counter continues after them.</summary>
    public static readonly DocumentNumberFormat SalesOrder = new("SO", 6, RestartsMonthly: true);

    /// <summary>SD-BR-652: quotations, QT + yymm of the quotation date + 6 digits.</summary>
    public static readonly DocumentNumberFormat Quotation = new("QT", 6, RestartsMonthly: true);

    /// <summary>SD-BR-106: DN + 7 digits, no month.</summary>
    public static readonly DocumentNumberFormat SalesInvoice = new("DN", 7, RestartsMonthly: false);

    /// <summary>SD-BR-164: SH + 7 digits, no month. Migrated shipments took their invoice number digits.</summary>
    public static readonly DocumentNumberFormat Shipment = new("SH", 7, RestartsMonthly: false);

    /// <summary>SD-BR-206: CM + yymm + 6 digits. A migrated 5-digit number in the same month is continued after (SD-BR-006).</summary>
    public static readonly DocumentNumberFormat CreditMemo = new("CM", 6, RestartsMonthly: true);

    /// <summary>MM-BR-017: PO + yymm + 6 digits. A 5-digit number already issued this month is continued after (SD-BR-006).</summary>
    public static readonly DocumentNumberFormat PurchaseOrder = new("PO", 6, RestartsMonthly: true);

    /// <summary>MM-BR-106: GR + yymm + 6 digits.</summary>
    public static readonly DocumentNumberFormat GoodsReceipt = new("GR", 6, RestartsMonthly: true);

    /// <summary>MM-BR-752: VI + yymm + 6 digits.</summary>
    public static readonly DocumentNumberFormat SupplierInvoice = new("VI", 6, RestartsMonthly: true);

    /// <summary>MM-BR-782: vendor returns, VR + yymm of the return date + 6 digits.</summary>
    public static readonly DocumentNumberFormat VendorReturn = new("VR", 6, RestartsMonthly: true);

    /// <summary>SD-BR-552: sales returns, SR + yymm of the return date + 6 digits.</summary>
    public static readonly DocumentNumberFormat SalesReturn = new("SR", 6, RestartsMonthly: true);

    /// <summary>MM-BR-951: AP payments, CP + yymm of the payment date + 6 digits (the legacy 5 digits are continued after).</summary>
    public static readonly DocumentNumberFormat ApPayment = new("CP", 6, RestartsMonthly: true);

    /// <summary>SD-BR-701: AR receipts, CR + yymm of the receipt date + 6 digits (the legacy 5 digits are continued after).</summary>
    public static readonly DocumentNumberFormat ArReceipt = new("CR", 6, RestartsMonthly: true);

    /// <summary>MM-BR-208: UR + yymm + 6 digits.</summary>
    public static readonly DocumentNumberFormat UnplannedReceipt = new("UR", 6, RestartsMonthly: true);

    /// <summary>MM-BR-308: CT + yymm + 6 digits.</summary>
    public static readonly DocumentNumberFormat StockCount = new("CT", 6, RestartsMonthly: true);

    /// <summary>MM-BR-607: stock movements (mm_goods_movement.document_no), ID + yymm + 10 digits.</summary>
    public static readonly DocumentNumberFormat GoodsMovement = new("ID", 10, RestartsMonthly: true);

    /// <summary>MM-BR-708: stock transfers, TR + yymm + 10 digits.</summary>
    public static readonly DocumentNumberFormat StockTransfer = new("TR", 10, RestartsMonthly: true);

    /// <summary>MM-BR-510: purchase simulations, PS + yymm of the simulation date + 10 digits.</summary>
    public static readonly DocumentNumberFormat PurchaseSimulation = new("PS", 10, RestartsMonthly: true);

    /// <summary>MM-BR-552: purchase requests, PR + yymm of the request date + 6 digits.</summary>
    public static readonly DocumentNumberFormat PurchaseRequest = new("PR", 6, RestartsMonthly: true);

    /// <summary>MM-BR-910: Pallets, PL + yymm of the receipt date + 6 digits.</summary>
    public static readonly DocumentNumberFormat Pallet = new("PL", 6, RestartsMonthly: true);

    /// <summary>SD-BR-514: Set assemblies and disassemblies, AS + yymm of the assembly date + 6 digits.</summary>
    public static readonly DocumentNumberFormat Assembly = new("AS", 6, RestartsMonthly: true);

    /// <summary>MM-BR-416: cost adjustments, CA + yymm of the closing target month + 4 digits.</summary>
    public static readonly DocumentNumberFormat CostAdjustment = new("CA", 4, RestartsMonthly: true);

    /// <summary>The sys_document_number.period of a document dated documentDt: yymm, or "" for continuous numbers.</summary>
    public string Period(DateOnly documentDt) =>
        RestartsMonthly ? documentDt.ToString("yyMM", CultureInfo.InvariantCulture) : "";

    /// <param name="lastNo">The last number issued in this period, or null when none was issued yet.</param>
    /// <returns>
    /// The number after lastNo, or sequence 1 when lastNo is null or not in this format. A shorter sequence in the same period
    /// is a migrated legacy number (SD-BR-006): the count continues after it with the full digits.
    /// </returns>
    /// <exception cref="DomainException">SD-E-006 when the sequence has no more digits.</exception>
    public string Next(DateOnly documentDt, string? lastNo)
    {
        var head = Prefix + Period(documentDt);
        long sequence = 1;
        if (lastNo is not null && lastNo.Length > head.Length && lastNo.Length <= head.Length + Digits && lastNo.StartsWith(head, StringComparison.Ordinal)
            && long.TryParse(lastNo.AsSpan(head.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var last))
        {
            sequence = last + 1;
        }
        var text = sequence.ToString(CultureInfo.InvariantCulture);
        if (text.Length > Digits)
        {
            throw new DomainException(Exhausted, head);
        }
        return head + text.PadLeft(Digits, '0');
    }
}
