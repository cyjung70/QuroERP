using QuroErp.Domain.Bc.Items;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;

namespace QuroErp.Domain.Mm.UnplannedReceipts;

/// <summary>The header of an unplanned receipt as it is saved: date, department, requester, remarks and default warehouse.</summary>
public sealed record UnplannedReceiptHeader(DateOnly UrDt, string Dept, string Requestor, string? Remarks, long WarehouseId);

/// <summary>
/// One line of a save. WarehouseId null is the header warehouse (MM-BR-703). LocationId null is Location '*' (MM-BR-713). LotId or
/// LotNo names a Lot the item already has; neither is Lot '*' (MM-BR-363, MM-BR-365).
/// </summary>
public sealed record UnplannedReceiptLineInput(
    long? ItemId, decimal? UrQty, decimal? UrAmt, long? WarehouseId, long? LocationId, long? LotId, string? LotNo);

/// <summary>A saved line: what it received, where, and on which Location and Lot.</summary>
public sealed record StoredUnplannedReceiptLine(
    long Id, int Seq, long ItemId, decimal UrQty, decimal UrAmt, long WarehouseId, long LocationId, long LotId, string LotNo);

/// <summary>The item master a line names: its code, type (ITEM_TYPE) and valid flag.</summary>
public sealed record UnplannedReceiptItem(long ItemId, string ItemCd, string? Type, string? ValidFlag)
{
    /// <summary>bc_item.valid_flag 'N' is not in use; anything else is.</summary>
    public bool InUse => ValidFlag != Item.ValidFlagNo;

    /// <summary>MM-BR-007: a Kit has no stock of its own; its components are received.</summary>
    public bool IsKit => Type == ItemStock.Kit;
}

/// <summary>
/// Rules of an unplanned receipt (MM-UC-005, unplanned-receipt.md MM-BR-201~208). The document only brings stock in; it has no
/// status, and the closing check (MM-BR-004) is its only change limit.
/// </summary>
public static class UnplannedReceiptRules
{
    /// <summary>A line qty is not above 0 (MM-BR-201). Arg: line number.</summary>
    public const string QtyCode = "MM-E-201";

    /// <summary>
    /// A line item does not exist, is not in use or keeps no stock (a Service) (MM-BR-202). Args: line number, item code (the id when
    /// it does not exist).
    /// </summary>
    public const string ItemCode = "MM-E-202";

    /// <summary>A line amount is below 0 (MM-BR-203). Arg: line number.</summary>
    public const string AmountCode = "MM-E-203";

    /// <summary>The date of a document with lines changes (MM-BR-205). Arg: receipt number.</summary>
    public const string DateChangedCode = "MM-E-205";

    /// <summary>A saved line comes back changed (MM-BR-206). Arg: line number.</summary>
    public const string LineChangedCode = "MM-E-206";

    /// <summary>A required field is empty. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>
    /// MM-BR-201~203: qty above 0, an item in use that keeps stock (a Kit is received as its components, MM-BR-007; a Service is
    /// refused, MM-BR-008) and an amount of 0 or more (0 is a free receipt).
    /// </summary>
    /// <param name="seq">The line number in the errors.</param>
    /// <param name="line">The line asked for.</param>
    /// <param name="item">The item master of the line, null when no item of the company has the id.</param>
    /// <exception cref="DomainException">MM-E-201, MM-E-202, MM-E-203; Common-E-005 for a missing item, qty or amount.</exception>
    public static void EnsureLine(int seq, UnplannedReceiptLineInput line, UnplannedReceiptItem? item)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.ItemId is null)
        {
            throw new DomainException(RequiredCode, $"lines[{seq - 1}].itemId");
        }
        if (line.UrQty is not { } qty)
        {
            throw new DomainException(RequiredCode, $"lines[{seq - 1}].urQty");
        }
        if (qty <= 0)
        {
            throw new DomainException(QtyCode, seq);
        }
        if (item is null)
        {
            throw new DomainException(ItemCode, seq, line.ItemId.Value);
        }
        if (!item.InUse || item.Type == ItemStock.Service)
        {
            throw new DomainException(ItemCode, seq, item.ItemCd);
        }
        if (line.UrAmt is not { } amount)
        {
            throw new DomainException(RequiredCode, $"lines[{seq - 1}].urAmt");
        }
        if (amount < 0)
        {
            throw new DomainException(AmountCode, seq);
        }
    }

    /// <summary>MM-BR-203: the receipt unit price is the amount over the qty; the movement keeps the amount as entered.</summary>
    public static decimal StockPrice(decimal urQty, decimal urAmt) => urQty == 0 ? 0m : urAmt / urQty;

    /// <summary>MM-BR-205: the date of a document with saved lines does not change; delete the lines and add them again.</summary>
    /// <exception cref="DomainException">MM-E-205 with the receipt number.</exception>
    public static void EnsureDateChange(string urNo, DateOnly storedDt, int storedLineCount, DateOnly urDt)
    {
        if (storedLineCount > 0 && storedDt != urDt)
        {
            throw new DomainException(DateChangedCode, urNo);
        }
    }

    /// <summary>
    /// MM-BR-206: a saved line comes back as it was; to change it, delete it and add a new one. A missing qty, amount, warehouse,
    /// Location or Lot keeps the saved one.
    /// </summary>
    /// <exception cref="DomainException">MM-E-206 with the line number.</exception>
    public static void EnsureUnchanged(StoredUnplannedReceiptLine stored, UnplannedReceiptLineInput line)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(line);
        var lotNo = line.LotNo?.Trim().ToUpperInvariant();
        if ((line.ItemId ?? stored.ItemId) != stored.ItemId
            || (line.UrQty ?? stored.UrQty) != stored.UrQty
            || (line.UrAmt ?? stored.UrAmt) != stored.UrAmt
            || (line.WarehouseId ?? stored.WarehouseId) != stored.WarehouseId
            || (line.LocationId ?? stored.LocationId) != stored.LocationId
            || (line.LotId ?? stored.LotId) != stored.LotId
            || (!string.IsNullOrEmpty(lotNo) && lotNo != stored.LotNo))
        {
            throw new DomainException(LineChangedCode, stored.Seq);
        }
    }
}
