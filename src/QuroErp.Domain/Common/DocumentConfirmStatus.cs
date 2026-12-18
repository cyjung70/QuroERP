namespace QuroErp.Domain.Common;

/// <summary>
/// Confirm status of sales orders, shipments, goods receipts and supplier invoices (document-state.md 1, BC-BR-601~604): a draft
/// made by the create API with draft: true moves no stock, balance or posting event and cannot be picked by the next document;
/// a screen save is confirmed at once. Apart from the progress status of each document.
/// </summary>
public static class DocumentConfirmStatus
{
    /// <summary>Major code of the values.</summary>
    public const string MajorCode = "CONFIRM_STATUS";

    /// <summary>Draft: saved without its stock, balance and posting event (BC-BR-602).</summary>
    public const string Draft = "DR";

    /// <summary>Confirmed: every existing document and every screen save (BC-BR-601).</summary>
    public const string Confirmed = "CF";

    /// <summary>A confirmed document is confirmed again (BC-BR-605); also a delete only a draft takes. Arg: document number. 409.</summary>
    public const string AlreadyConfirmedCode = "BC-E-601";

    /// <summary>A draft is unconfirmed (BC-BR-608), or a draft shipment voided (BC-BR-604). Arg: document number. 409.</summary>
    public const string DraftCode = "BC-E-602";

    /// <summary>
    /// The document has a next-stage document, even a draft one, so it cannot be unconfirmed (BC-BR-607). Args: next document type
    /// (<see cref="NextDocumentType"/>), next document number. 422.
    /// </summary>
    public const string NextStageCode = "BC-E-603";

    /// <summary>The next document picks a draft (BC-BR-603). Arg: document number of the draft. 422.</summary>
    public const string DraftPickedCode = "BC-E-604";

    /// <summary>A bulk confirmation sends more documents than <see cref="BatchLimit"/> (BC-BR-606). Arg: the limit. 400.</summary>
    public const string BatchLimitCode = "BC-E-605";

    /// <summary>Most documents one bulk confirmation takes (BC-BR-606).</summary>
    public const int BatchLimit = 200;

    /// <summary>The status a create saves: draft when the request asks for it, else confirmed (BC-BR-601).</summary>
    public static string OfCreate(bool? draft) => draft == true ? Draft : Confirmed;

    /// <summary>True for a draft.</summary>
    public static bool IsDraft(string? confirmStatus) => confirmStatus == Draft;

    /// <summary>BC-BR-606: true when one bulk confirmation may take this many documents.</summary>
    public static bool WithinBatchLimit(int count) => count <= BatchLimit;

    /// <summary>BC-BR-607: the document has no next-stage document, so it may be unconfirmed.</summary>
    /// <exception cref="DomainException">BC-E-603 with the type and number of the first next-stage document.</exception>
    public static void EnsureNoNextStage(NextDocument? next)
    {
        if (next is not null)
        {
            throw new DomainException(NextStageCode, next.Type, next.DocNo);
        }
    }

    /// <summary>
    /// BC-BR-610: the canUnconfirm of a read: a confirmed document without a next-stage document whose date is in an open
    /// inventory month (BC-BR-607, BC-BR-608). <paramref name="lastClosedMonthEnd"/> is the last day of the last closed month,
    /// null when no month is closed.
    /// </summary>
    public static bool CanUnconfirm(string? confirmStatus, NextDocument? next, DateOnly documentDt, DateOnly? lastClosedMonthEnd) =>
        confirmStatus == Confirmed && next is null && (lastClosedMonthEnd is not { } end || documentDt > end);

    /// <summary>
    /// BC-BR-603: the next document cannot pick a draft. <paramref name="picked"/> is the number and confirm status of every source
    /// document the save picks; the first draft is refused.
    /// </summary>
    /// <exception cref="DomainException">BC-E-604 with the number of the draft.</exception>
    public static void EnsureNoDraft(IEnumerable<(string DocNo, string ConfirmStatus)> picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        foreach (var (docNo, confirmStatus) in picked)
        {
            if (IsDraft(confirmStatus))
            {
                throw new DomainException(DraftPickedCode, docNo);
            }
        }
    }
}

/// <summary>A next-stage document that keeps a document from being unconfirmed (document-state.md 4, BC-BR-607).</summary>
/// <param name="Type">One of <see cref="NextDocumentType"/>.</param>
/// <param name="DocNo">Its document number.</param>
public sealed record NextDocument(string Type, string DocNo);

/// <summary>The next-stage document types of document-state.md 4, the first argument of BC-E-603.</summary>
public static class NextDocumentType
{
    /// <summary>A shipment of a sales order line (not void).</summary>
    public const string Shipment = "SHIPMENT";

    /// <summary>A sales invoice that bills a shipment line, or an invoice of a sales order line (not void).</summary>
    public const string SalesInvoice = "SALES_INVOICE";

    /// <summary>A supplier invoice that matches a goods receipt line (not void).</summary>
    public const string SupplierInvoice = "SUPPLIER_INVOICE";

    /// <summary>A vendor return of a goods receipt (not void).</summary>
    public const string VendorReturn = "VENDOR_RETURN";

    /// <summary>A payment that clears a supplier invoice, and so a Debit Memo applied with it.</summary>
    public const string ApPayment = "AP_PAYMENT";
}
