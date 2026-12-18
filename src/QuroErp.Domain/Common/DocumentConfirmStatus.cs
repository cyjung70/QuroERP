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
