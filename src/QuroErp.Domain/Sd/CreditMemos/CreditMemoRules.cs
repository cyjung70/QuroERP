using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Domain.Sd.SalesInvoices;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Domain.Sd.Shipments;

namespace QuroErp.Domain.Sd.CreditMemos;

/// <summary>
/// A Credit Memo line as the request sends it: qty above 0 and the price as entered (SD-BR-201). Id is a saved line the save
/// changes (SD-BR-211); null is a new line. A null tax code takes the item's default.
/// </summary>
public sealed record CreditMemoLineInput(long? Id, long ItemId, string? ItemName, decimal DnQty, decimal DnPrc, long? TaxCodeId);

/// <summary>A checked Credit Memo line, still positive as entered; the save stores qty and amounts negative (SD-BR-201).</summary>
public sealed record CreditMemoLine(long? Id, int Seq, long ItemId, string? ItemName, decimal DnQty, decimal DnPrc, long TaxCodeId);

/// <summary>
/// What the line checks need from masters: the type and code of each item that exists, the tax codes in use and the default tax
/// code of each item (SD-BR-033, BC-BR-525).
/// </summary>
public sealed record CreditMemoMasters(
    IReadOnlyDictionary<long, string> ItemTypes, IReadOnlyDictionary<long, string> ItemCodes, IReadOnlySet<long> TaxCodeIds,
    IReadOnlyDictionary<long, long> DefaultTaxCodeIds);

/// <summary>
/// Credit Memo (price adjustment, SD-UC-004, docs/business-rules/SD/credit-memo.md) checked on the server before save. A Credit
/// Memo is an sd_sales_invoice row of type CM. Its amounts are <see cref="ShipmentInvoice"/>'s on the positive values, stored
/// negative. It never moves stock (SD-BR-205, SD-BR-210).
/// </summary>
public static class CreditMemoRules
{
    /// <summary>Line qty is not above 0. Arg: line number.</summary>
    public const string QtyCode = "SD-E-201";

    /// <summary>Line price is 0. Arg: line number.</summary>
    public const string PriceCode = "SD-E-202";

    /// <summary>The Credit Memo is applied, or a sales return or cancellation made it. Arg: Credit Memo number.</summary>
    public const string LockedCode = "SD-E-203";

    /// <summary>The line item is not an Inventory or Service item. Args: line number, item code.</summary>
    public const string ItemTypeCode = "SD-E-207";

    /// <summary>A saved Credit Memo's customer cannot change.</summary>
    public const string CustomerLockedCode = "SD-E-212";

    /// <summary>A saved Credit Memo's date moves to another month. Arg: Credit Memo number.</summary>
    public const string MonthLockedCode = "SD-E-213";

    /// <summary>A migrated Credit Memo that took stock back is read only. Arg: Credit Memo number.</summary>
    public const string RestockedCode = "SD-E-214";

    /// <summary>The Credit Memo has no lines, or its total (stored, negative) is not below 0.</summary>
    public const string TotalCode = "SD-E-215";

    /// <summary>
    /// The currency differs from the original invoice's. Args: Credit Memo currency, invoice currency. Not raised yet: a Credit Memo
    /// entered here has no original invoice; the sales return (TASK-SD-065) checks it when it makes its Credit Memo.
    /// </summary>
    public const string CurrencyCode = "SD-E-231";

    /// <summary>Common-E-005 with the field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>Common-E-006 with the id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>Reasons cm_reason01 to cm_reason08 (SD-BR-208).</summary>
    public const int ReasonCount = 8;

    /// <summary>
    /// SD-BR-205: a new Credit Memo takes no stock back; the column only keeps what migrated Credit Memos did. The repositories
    /// still write the literal false; the sales return (TASK-SD-065) is to use this value when it makes its Credit Memo.
    /// </summary>
    public const bool Restock = false;

    /// <summary>SD-BR-212: a saved Credit Memo keeps its customer.</summary>
    /// <exception cref="DomainException">SD-E-212 when the request names another customer.</exception>
    public static void EnsureSameCustomer(long storedCustomerId, long requestCustomerId)
    {
        if (storedCustomerId != requestCustomerId)
        {
            throw new DomainException(CustomerLockedCode);
        }
    }

    /// <summary>
    /// SD-BR-203, SD-BR-211: a Credit Memo changes or is deleted only before it is applied (total = balance), and never when a sales
    /// return (SD-BR-558) or an unshipped cancellation (SD-BR-146) made it. A void Credit Memo (VO, a migrated one or one a voided
    /// return left) is never changed: its total and balance are both 0, so the balance check alone would let it open again.
    /// </summary>
    /// <exception cref="DomainException">SD-E-203 with the Credit Memo number.</exception>
    public static void EnsureEditable(string dnNo, string? storedStatus, decimal totDnAmt, decimal balAmt, bool madeByDocument)
    {
        if (storedStatus == SalesInvoiceStatus.Void || madeByDocument || totDnAmt != balAmt)
        {
            throw new DomainException(LockedCode, dnNo);
        }
    }

    /// <summary>
    /// SD-BR-214: a migrated Credit Memo that took stock back (restock = true, SD-BR-205) is read only: no change, delete or void,
    /// as no stock movement takes it back.
    /// </summary>
    /// <exception cref="DomainException">SD-E-214 with the Credit Memo number.</exception>
    public static void EnsureNotRestocked(string dnNo, bool restocked)
    {
        if (restocked)
        {
            throw new DomainException(RestockedCode, dnNo);
        }
    }

    /// <summary>
    /// SD-BR-213: a saved Credit Memo's date moves only within its month, as its number (CM + yymm, SD-BR-206) and rate
    /// (SD-BR-231) come from the first date.
    /// </summary>
    /// <exception cref="DomainException">SD-E-213 with the Credit Memo number.</exception>
    public static void EnsureSameMonth(string dnNo, DateOnly storedDnDt, DateOnly requestDnDt)
    {
        if (storedDnDt.Year != requestDnDt.Year || storedDnDt.Month != requestDnDt.Month)
        {
            throw new DomainException(MonthLockedCode, dnNo);
        }
    }

    /// <summary>
    /// SD-BR-215: a Credit Memo has one line or more and its stored total is below 0 (above 0 on screen). A line with a negative
    /// price (SD-BR-202) is allowed only within this total.
    /// </summary>
    /// <exception cref="DomainException">SD-E-215.</exception>
    public static void EnsureTotal(int lineCount, decimal storedTotDnAmt)
    {
        if (lineCount == 0 || storedTotDnAmt >= 0)
        {
            throw new DomainException(TotalCode);
        }
    }

    /// <summary>SD-BR-208: the eight reasons, each false unless the request checks it.</summary>
    public static IReadOnlyList<bool> Reasons(IReadOnlyList<bool>? requested) =>
        [.. Enumerable.Range(0, ReasonCount).Select(i => requested is { } r && i < r.Count && r[i])];

    /// <summary>
    /// SD-BR-201, SD-BR-202, SD-BR-207: checks one line. The item is an Inventory or Service item; the tax code is the request's or
    /// the item's default and is in use. No discount and no link to an invoice.
    /// </summary>
    /// <exception cref="DomainException">
    /// SD-E-004 for an unknown item, SD-E-207 for another item type, SD-E-201, SD-E-202, Common-E-005 without a tax code.
    /// </exception>
    public static CreditMemoLine Line(CreditMemoLineInput input, int seq, CreditMemoMasters masters)
    {
        if (!masters.ItemTypes.TryGetValue(input.ItemId, out var type))
        {
            throw new DomainException(SalesOrderEntryRules.ItemCode, seq);
        }
        if (type is not (ItemStock.Inventory or ItemStock.Service))
        {
            throw new DomainException(ItemTypeCode, seq, masters.ItemCodes.GetValueOrDefault(input.ItemId) ?? string.Empty);
        }
        if (input.DnQty <= 0)
        {
            throw new DomainException(QtyCode, seq);
        }
        if (input.DnPrc == 0)
        {
            throw new DomainException(PriceCode, seq);
        }
        var taxCodeId = input.TaxCodeId ?? masters.DefaultTaxCodeIds.GetValueOrDefault(input.ItemId);
        if (!masters.TaxCodeIds.Contains(taxCodeId))
        {
            throw new DomainException(RequiredCode, "taxCodeId");
        }
        return new CreditMemoLine(input.Id, seq, input.ItemId, input.ItemName, input.DnQty, input.DnPrc, taxCodeId);
    }

    /// <summary>SD-BR-201: a positive value as entered is stored negative, and a stored value is shown positive.</summary>
    public static decimal Flip(decimal value) => value == 0 ? 0m : -value;

    /// <summary>SD-BR-201, SD-BR-209: the line amounts stored negative.</summary>
    public static ShipmentInvoiceLineAmounts Stored(ShipmentInvoiceLineAmounts amounts) =>
        new(amounts.Seq, Flip(amounts.DnAmt), Flip(amounts.SupplyAmt), Flip(amounts.TaxAmt));

    /// <summary>SD-BR-209: the totals stored negative; balance = total before the Credit Memo is applied.</summary>
    public static ShipmentInvoiceTotals Stored(ShipmentInvoiceTotals totals) =>
        new(Flip(totals.SupplyAmt), Flip(totals.TaxAmt), Flip(totals.TotDnAmt), Flip(totals.TotBaseAmt));

    /// <summary>SD-BR-204: the status by the invoice formula (SD-BR-105) on the stored total and balance.</summary>
    public static string Status(string? storedStatus, decimal totDnAmt, decimal balAmt) =>
        SalesInvoiceStatus.Of(storedStatus == SalesInvoiceStatus.Void, totDnAmt, balAmt);

    /// <summary>
    /// SD-BR-231: a Credit Memo with an original invoice (made by a sales return, SD-BR-557) is in that invoice's currency. A Credit
    /// Memo entered directly has none and takes the customer's currency. Kept for the sales return (TASK-SD-065), which calls it
    /// when it makes its Credit Memo.
    /// </summary>
    /// <exception cref="DomainException">SD-E-231 with both currencies.</exception>
    public static void EnsureCurrency(string currencyCode, string? originalCurrencyCode)
    {
        if (originalCurrencyCode is not null && currencyCode != originalCurrencyCode)
        {
            throw new DomainException(CurrencyCode, currencyCode, originalCurrencyCode);
        }
    }
}
