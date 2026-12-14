using System.Data;
using QuroErp.Application.Common.Auth;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseRequests;

namespace QuroErp.Application.Mm.PurchaseRequests;

/// <summary>A purchase order line as the link check needs it: its order seq, item, quantity and linked request line.</summary>
public sealed record PurchaseOrderLinkLine(int Seq, long ItemId, decimal PoQty, long? PurchaseRequestLineId);

/// <summary>
/// What purchase orders do to purchase requests, in the order's transaction: the import check before a save (MM-BR-554) and the
/// ordered quantity and status after a save, delete or cancel (MM-BR-553, MM-BR-555).
/// </summary>
public sealed class PurchaseRequestLinks(IPurchaseRequestRepository requests, ICompanyContext companyContext)
{
    /// <summary>A linked request line does not exist in the company. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>
    /// MM-BR-554 for the order lines that link a request line. Locks the requests, so concurrent orders take the remaining quantity
    /// one after the other.
    /// </summary>
    /// <param name="purchaseOrderId">The saved order, null for a new one.</param>
    /// <param name="before">The order's lines before the save; empty for a new order.</param>
    /// <exception cref="DomainException">MM-E-554; Common-E-006 when a request line does not exist.</exception>
    public async Task EnsureImportAsync(
        long? purchaseOrderId, long vendorId, IReadOnlyList<PurchaseOrderLinkLine> lines, IReadOnlyList<PurchaseOrderLinkLine> before,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var linked = lines.Where(l => l.PurchaseRequestLineId is not null).GroupBy(l => l.PurchaseRequestLineId!.Value).ToList();
        if (linked.Count == 0)
        {
            return;
        }
        var ids = linked.Select(g => g.Key).ToList();
        var targets = (await requests.LockLinkTargetsAsync(ids, companyContext.CompanyId, transaction, cancellationToken)).ToDictionary(t => t.Id);
        if (ids.Where(id => !targets.ContainsKey(id)).Select(id => (long?)id).FirstOrDefault() is { } missing)
        {
            throw new DomainException(NotFoundCode, missing);
        }
        var links = await requests.FindOrderLinksAsync(ids, companyContext.CompanyId, transaction, cancellationToken);
        PurchaseRequestRules.EnsureImport(linked.Select(g =>
        {
            var target = targets[g.Key];
            return new PurchaseRequestImport(
                g.Min(l => l.Seq), target.RequestNo, target.Seq, target.Status, target.VendorId, target.ItemId, target.Qty,
                PurchaseRequestRules.OrderedQty(links.Where(l => l.RequestLineId == g.Key && l.PurchaseOrderId != purchaseOrderId)),
                before.Where(b => b.PurchaseRequestLineId == g.Key).Sum(b => b.PoQty), vendorId, [.. g.Select(l => l.ItemId).Distinct()],
                g.Sum(l => l.PoQty));
        }));
    }

    /// <summary>
    /// MM-BR-555 and MM-BR-553 after the order's lines changed: the ordered quantity of every request line the order linked before
    /// or links now, and the status of their requests (a closed request stays closed).
    /// </summary>
    public async Task RecalculateAsync(IEnumerable<long?> requestLineIds, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var ids = requestLineIds.OfType<long>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }
        var links = await requests.FindOrderLinksAsync(ids, companyContext.CompanyId, transaction, cancellationToken);
        await requests.SetOrderedQtyAsync(
            ids.ToDictionary(id => id, id => PurchaseRequestRules.OrderedQty(links.Where(l => l.RequestLineId == id))),
            companyContext.CompanyId, transaction, cancellationToken);
        var lines = await requests.FindStatusInputsAsync(ids, companyContext.CompanyId, transaction, cancellationToken);
        foreach (var request in lines.GroupBy(l => (l.PurchaseRequestId, l.Status)))
        {
            var status = PurchaseRequestRules.Status(
                request.Key.Status == PurchaseRequestStatus.Closed, request.Select(l => l.OrderedQty));
            if (status != request.Key.Status)
            {
                await requests.RecalculateStatusAsync(request.Key.PurchaseRequestId, status, companyContext.CompanyId, transaction, cancellationToken);
            }
        }
    }
}
