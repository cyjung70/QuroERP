namespace QuroErp.Domain.Common;

/// <summary>
/// Confirm status of a sales order, shipment, goods receipt or supplier invoice (Major CONFIRM_STATUS, document-state.md 1,
/// BC-BR-601). It is apart from the document's progress status.
/// </summary>
public static class ConfirmStatus
{
    /// <summary>Draft: made by the API with draft: true. No stock, balance or posting event (BC-BR-602).</summary>
    public const string Draft = "DR";

    /// <summary>Confirmed: saved from the screen or confirmed. Stock, balances and posting events are written.</summary>
    public const string Confirmed = "CF";

    /// <summary>The status a new document is saved with: draft only when the request asks for it (BC-BR-601).</summary>
    public static string ForNew(bool? draft) => draft == true ? Draft : Confirmed;

    public static bool IsDraft(string? status) => status == Draft;
}

/// <summary>The documents that have a confirm status (document-state.md 1).</summary>
public enum ConfirmDocument
{
    SalesOrder,
    Shipment,
    GoodsReceipt,
    SupplierInvoice,
}

/// <summary>Rules of draft documents (BC-BR-601~604).</summary>
public static class DocumentConfirmRules
{
    /// <summary>BC-E-604: a draft document cannot be taken by the next step (args: document number).</summary>
    public const string DraftReferencedCode = "BC-E-604";

    /// <summary>
    /// BC-BR-603: the next step takes confirmed documents only (a shipment does not ship a draft order, an invoice does not match a
    /// draft receipt).
    /// </summary>
    /// <param name="draftNos">Numbers of the draft documents the request names.</param>
    /// <exception cref="DomainException">BC-E-604 with the first draft document number.</exception>
    public static void EnsureNoDraft(IEnumerable<string> draftNos)
    {
        ArgumentNullException.ThrowIfNull(draftNos);
        var first = draftNos.FirstOrDefault();
        if (first is not null)
        {
            throw new DomainException(DraftReferencedCode, first);
        }
    }
}
