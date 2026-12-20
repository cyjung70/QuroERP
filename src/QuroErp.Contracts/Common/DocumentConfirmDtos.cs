namespace QuroErp.Contracts.Common;

/// <summary>
/// Route parts of the confirm API of sales orders, shipments, goods receipts and supplier invoices (document-state.md 3):
/// <c>POST {Base}/{id}/confirm</c> confirms one draft, <c>POST {Base}/confirm</c> confirms several.
/// </summary>
public static class DocumentConfirmRoutes
{
    /// <summary>POST {Base}/{id}/confirm with the document's confirm request; POST {Base}/confirm with <see cref="ConfirmDocumentsRequest"/>.</summary>
    public const string Confirm = "confirm";

    /// <summary>POST {Base}/{id}/unconfirm with <see cref="UnconfirmDocumentRequest"/> (document-state.md 4). There is no bulk unconfirm.</summary>
    public const string Unconfirm = "unconfirm";
}

/// <summary>
/// Takes one confirmed document back to a draft (document-state.md 4, BC-BR-607, BC-BR-608): POST {Base}/{id}/unconfirm. Version is
/// the updatedAt the document was read with; another value is 409 Common-E-004.
/// </summary>
public sealed record UnconfirmDocumentRequest(DateTimeOffset Version);

/// <summary>
/// Bulk confirmation (document-state.md 3, BC-BR-606): each document is confirmed in its own transaction, so one that fails leaves
/// the others confirmed. At most 200 items; more is 400 BC-E-605.
/// </summary>
/// <param name="Items">The drafts to confirm with the version (updatedAt) each was read with.</param>
/// <param name="ConfirmWarnings">
/// True confirms a document even when it has a warning to answer (credit limit, over-receipt, price difference). False leaves such
/// a document a draft and returns its warnings, so the screen asks once and sends those documents again with true.
/// </param>
public sealed record ConfirmDocumentsRequest(IReadOnlyList<ConfirmDocumentItem>? Items, bool ConfirmWarnings = false);

/// <summary>One document of a bulk confirmation.</summary>
/// <param name="Id">Header id.</param>
/// <param name="Version">The updatedAt the document was read with; another value is Common-E-004 for this document.</param>
public sealed record ConfirmDocumentItem(long Id, DateTimeOffset Version);

/// <summary>200 of a bulk confirmation: one result per item, in the order sent.</summary>
public sealed record ConfirmDocumentsResponse(IReadOnlyList<ConfirmDocumentResult> Results);

/// <summary>
/// What happened to one document of a bulk confirmation (BC-BR-606).
/// </summary>
/// <param name="Id">Header id as sent.</param>
/// <param name="Ok">True when the document is confirmed now.</param>
/// <param name="Code">
/// Message code why it was not confirmed: the error code the single confirm would answer (BC-E-601, Common-E-004, Common-E-006,
/// a rule of the document), or the first warning code when a warning is left to answer. Null when Ok.
/// </param>
/// <param name="Args">Message arguments of Code.</param>
/// <param name="Errors">The cell errors (row, column, reason) when the document's values break the field rules (BC-BR-683).</param>
/// <param name="Warnings">The warnings to answer when ConfirmWarnings was false (code, args).</param>
public sealed record ConfirmDocumentResult(
    long Id,
    bool Ok,
    string? Code = null,
    IReadOnlyList<string>? Args = null,
    IReadOnlyList<FieldErrorDto>? Errors = null,
    IReadOnlyList<ApiWarning>? Warnings = null);
