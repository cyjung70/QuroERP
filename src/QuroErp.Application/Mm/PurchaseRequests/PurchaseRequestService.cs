using System.Data;
using QuroErp.Application.Bc.FieldPolicies;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Domain.Bc.FieldPolicies;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseRequests;
using QuroErp.Domain.Mm.Warehouses;

namespace QuroErp.Application.Mm.PurchaseRequests;

/// <summary>
/// Purchase requests (MM-UC-031): list, find, save, delete, close, reopen, and the open lines purchase orders import
/// (MM-BR-554). Every write locks the header row and checks updatedAt (409). Saves go through the screen's field policy
/// (field-policy.md, Mm.PurchaseRequest). There is no approval step.
/// </summary>
public sealed class PurchaseRequestService(
    IPurchaseRequestRepository requests,
    DocumentNumberService numbers,
    IWarehouseRepository warehouseMasters,
    FieldPolicyService fieldPolicies,
    IUnitOfWorkFactory unitOfWork,
    ICompanyContext companyContext)
{
    /// <summary>The field policy screen code (field-policy.md "필드 키").</summary>
    public const string ScreenCode = "Mm.PurchaseRequest";

    /// <summary>The field policy area of the line grid: Mm.PurchaseRequest.Line.{property}.</summary>
    public const string LineArea = "Line";

    /// <summary>The request, a user, warehouse or vendor does not exist. Arg: id.</summary>
    public const string NotFoundCode = "Common-E-006";

    /// <summary>A required value is missing. Arg: field name.</summary>
    public const string RequiredCode = "Common-E-005";

    /// <summary>The Common-E-005 argument when a new request has no signed-in user (an API key).</summary>
    public const string RequesterField = "RequesterId";

    public async Task<IReadOnlyList<PurchaseRequestSummaryDto>> SearchAsync(PurchaseRequestSearchQuery query, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await requests.SearchAsync(query, PurchaseRequestRoutes.MaxListSize, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows.Select(r => new PurchaseRequestSummaryDto(
            r.Id, r.RequestNo, r.Status, r.RequesterId, r.RequesterName, r.RequestDt, r.NeedDt, r.LineCount))];
    }

    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PurchaseRequestDto> GetAsync(long id, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>Saves a new OP request with the next PR number of the request date's month (MM-BR-551, MM-BR-552).</summary>
    /// <param name="currentUserId">sys_app_user.id of the signed-in user, the requester; null for an API key, which cannot create one.</param>
    /// <exception cref="DomainException">MM-E-551, MM-E-710; BC-E-432; Common-E-005, Common-E-006.</exception>
    public async Task<PurchaseRequestDto> CreateAsync(
        SavePurchaseRequestRequest request, long? currentUserId, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var write = await PrepareAsync(request, currentUserId, stored: null, storedLines: [], uow.Transaction, cancellationToken);
        var requestNo = await numbers.NextAsync(DocumentNumberFormat.PurchaseRequest, write.Header.RequestDt, user, uow.Transaction, cancellationToken);
        var id = await requests.InsertAsync(requestNo, write, user, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <summary>
    /// Saves a request that is not closed; ordered lines stay, keep their item and keep at least their ordered quantity (MM-BR-556).
    /// The stored requester stays whoever saves it (MM-BR-551).
    /// </summary>
    /// <exception cref="DomainException">MM-E-556 and the checks of <see cref="CreateAsync"/>.</exception>
    /// <exception cref="ConcurrencyException">updatedAt is missing or differs, or a line is not one of the request's.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task<PurchaseRequestDto> UpdateAsync(
        long id, SavePurchaseRequestRequest request, long? currentUserId, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, request.UpdatedAt ?? default, uow.Transaction, cancellationToken);
        PurchaseRequestRules.EnsureChangeable(row.Status, row.RequestNo);
        var lines = await requests.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        var write = await PrepareAsync(request, currentUserId, row, lines, uow.Transaction, cancellationToken);
        PurchaseRequestRules.EnsureLineChanges(
            [.. lines.Select(l => new PurchaseRequestStoredLine(l.Id, l.Seq, l.ItemId, l.OrderedQty))], write.Lines, row.RequestNo);
        if (!await requests.UpdateAsync(id, write, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    /// <exception cref="DomainException">MM-E-556 when the request is closed or has an ordered line.</exception>
    /// <exception cref="ConcurrencyException">updatedAt differs from the stored row.</exception>
    /// <exception cref="NotFoundException">Common-E-006.</exception>
    public async Task DeleteAsync(long id, DateTimeOffset updatedAt, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        var lines = await requests.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        PurchaseRequestRules.EnsureDeletable(
            row.Status, lines.Select(l => new PurchaseRequestStoredLine(l.Id, l.Seq, l.ItemId, l.OrderedQty)), row.RequestNo);
        if (!await requests.DeleteAsync(id, updatedAt, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        await uow.CommitAsync(cancellationToken);
    }

    /// <summary>OP or PO → CL: the remaining quantity is not imported any more (MM-BR-553).</summary>
    /// <exception cref="DomainException">MM-E-556 when it is closed already.</exception>
    public async Task<PurchaseRequestDto> CloseAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        PurchaseRequestRules.EnsureClosable(row.Status, row.RequestNo);
        return await SetStatusAsync(uow, row, PurchaseRequestStatus.Closed, user, cancellationToken);
    }

    /// <summary>CL → the status the ordered quantities give, OP or PO (MM-BR-553).</summary>
    /// <exception cref="DomainException">MM-E-556 when it is not closed.</exception>
    public async Task<PurchaseRequestDto> ReopenAsync(long id, DateTimeOffset updatedAt, string user, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var row = await LockAsync(id, updatedAt, uow.Transaction, cancellationToken);
        PurchaseRequestRules.EnsureReopenable(row.Status, row.RequestNo);
        var lines = await requests.FindLinesAsync(id, companyContext.CompanyId, uow.Transaction, cancellationToken);
        return await SetStatusAsync(
            uow, row, PurchaseRequestRules.Status(closed: false, lines.Select(l => l.OrderedQty)), user, cancellationToken);
    }

    /// <summary>"요청 가져오기" of the purchase order screen (MM-BR-554): the open lines the vendor's order can take.</summary>
    /// <exception cref="BadRequestException">400 Common-E-005 without a vendor.</exception>
    public async Task<IReadOnlyList<OpenPurchaseRequestLineDto>> OpenLinesAsync(long? vendorId, CancellationToken cancellationToken)
    {
        if (vendorId is not > 0)
        {
            throw new BadRequestException(RequiredCode, "vendorId");
        }
        await using var uow = await unitOfWork.BeginAsync(cancellationToken);
        var rows = await requests.FindOpenLinesAsync(vendorId.Value, companyContext.CompanyId, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return [.. rows
            .Where(r => PurchaseRequestRules.IsImportable(r.Status, r.Qty, r.OrderedQty, r.VendorId, vendorId.Value))
            .Select(r => new OpenPurchaseRequestLineDto(
                r.PurchaseRequestLineId, r.PurchaseRequestId, r.RequestNo, r.Seq, r.RequestDt, r.NeedDt, r.RequesterName, r.ItemId, r.ItemCd,
                r.ItemName, r.Unit, r.Qty, r.OrderedQty, PurchaseRequestRules.RemainingQty(r.Qty, r.OrderedQty), r.WarehouseId,
                r.WarehouseName, r.VendorId))];
    }

    private async Task<PurchaseRequestDto> SetStatusAsync(
        IUnitOfWork uow, PurchaseRequestRow row, string status, string user, CancellationToken cancellationToken)
    {
        if (!await requests.SetStatusAsync(row.Id, status, row.UpdatedAt, user, companyContext.CompanyId, uow.Transaction, cancellationToken))
        {
            throw new ConcurrencyException();
        }
        var dto = await ReadAsync(row.Id, uow.Transaction, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return dto;
    }

    private async Task<PurchaseRequestRow> LockAsync(long id, DateTimeOffset updatedAt, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await requests.FindAsync(id, forUpdate: true, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        return row.UpdatedAt == updatedAt ? row : throw new ConcurrencyException();
    }

    // The field policy first (BC-BR-432, BC-BR-434), then the defaults, the masters and the Domain check (MM-BR-551)
    private async Task<PurchaseRequestWrite> PrepareAsync(
        SavePurchaseRequestRequest request, long? currentUserId, PurchaseRequestRow? stored, IReadOnlyList<PurchaseRequestLineRow> storedLines,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var policy = await fieldPolicies.LoadAsync(ScreenCode, transaction, cancellationToken);
        var linePolicy = policy.Area(LineArea);
        var storedById = storedLines.ToDictionary(l => l.Id);
        request = FieldPolicyService.Validate(policy, request, stored is null ? null : StoredRequest(stored));
        var lines = (request.Lines ?? []).Select(l => FieldPolicyService.Validate(
            linePolicy, l, l.Id is { } lineId && storedById.TryGetValue(lineId, out var s) ? StoredLine(s) : null)).ToList();

        // MM-BR-551: a new request belongs to the signed-in user who saves it; a change keeps the stored requester
        var requesterId = stored?.RequesterId ?? currentUserId ?? throw new DomainException(RequiredCode, RequesterField);
        var header = new PurchaseRequestHeader(requesterId, request.RequestDt, request.NeedDt, Clean(request.Remarks));
        var inputs = lines.Select(l => new PurchaseRequestLineInput(l.Id, l.ItemId, l.Qty, l.WarehouseId, l.VendorId)).ToList();

        var itemTypes = await requests.FindItemTypesAsync([.. inputs.Select(l => l.ItemId).Distinct()], companyContext.CompanyId, transaction, cancellationToken);
        PurchaseRequestRules.Check(header, inputs, itemTypes);

        // MM-BR-710: the request warehouse becomes the order line's, so users cannot pick the consignment warehouse. MM-BR-704: a
        // saved line may keep its warehouse after it is set not in use
        var changed = inputs
            .Where(l => l.Id is not { } lineId || !storedById.TryGetValue(lineId, out var s) || s.WarehouseId != l.WarehouseId)
            .Select(l => l.WarehouseId).Distinct().ToList();
        WarehouseRules.EnsureUserSelectable(
            changed.Select(id => (long?)id), await warehouseMasters.FindConsignmentAsync(companyContext.CompanyId, transaction, cancellationToken));
        var usable = await requests.FindUsableWarehousesAsync(changed, companyContext.CompanyId, transaction, cancellationToken);
        if (changed.Where(id => !usable.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } badWarehouse)
        {
            throw new DomainException(NotFoundCode, badWarehouse);
        }
        var vendorIds = inputs.Select(l => l.VendorId).OfType<long>().Distinct().ToList();
        var vendors = await requests.FindVendorsAsync(vendorIds, companyContext.CompanyId, transaction, cancellationToken);
        if (vendorIds.Where(id => !vendors.Contains(id)).Select(id => (long?)id).FirstOrDefault() is { } badVendor)
        {
            throw new DomainException(NotFoundCode, badVendor);
        }
        return new PurchaseRequestWrite(header, inputs);
    }

    private static SavePurchaseRequestRequest StoredRequest(PurchaseRequestRow r) => new()
    {
        RequestDt = r.RequestDt,
        NeedDt = r.NeedDt,
        Remarks = r.Remarks,
        UpdatedAt = r.UpdatedAt,
    };

    private static SavePurchaseRequestLineRequest StoredLine(PurchaseRequestLineRow l) => new()
    {
        Id = l.Id,
        ItemId = l.ItemId,
        Qty = l.Qty,
        WarehouseId = l.WarehouseId,
        VendorId = l.VendorId,
    };

    private async Task<PurchaseRequestDto> ReadAsync(long id, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var r = await requests.FindAsync(id, forUpdate: false, companyContext.CompanyId, transaction, cancellationToken)
            ?? throw new NotFoundException(NotFoundCode, id);
        var lines = await requests.FindLinesAsync(id, companyContext.CompanyId, transaction, cancellationToken);
        return new PurchaseRequestDto(
            r.Id, r.RequestNo, r.Status, r.RequesterId, r.RequesterName, r.RequestDt, r.NeedDt, r.Remarks,
            [.. lines.Select(l => new PurchaseRequestLineDto(
                l.Id, l.Seq, l.ItemId, l.ItemCd, l.ItemName, l.Unit, l.Qty, l.WarehouseId, l.WarehouseName, l.VendorId, l.VendorName,
                l.OrderedQty, PurchaseRequestRules.RemainingQty(l.Qty, l.OrderedQty)))],
            r.UpdatedAt, r.CreatedAt, r.CreatedBy, r.UpdatedBy);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
