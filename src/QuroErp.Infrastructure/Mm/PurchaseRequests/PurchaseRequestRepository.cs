using System.Data;
using Dapper;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Domain.Mm.PurchaseRequests;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.PurchaseRequests;

/// <summary>
/// Purchase requests of the signed-in company (MM-UC-031). Users, items, warehouses and vendors are looked up in the company, so
/// another company's id is not found.
/// </summary>
internal sealed class PurchaseRequestRepository : IPurchaseRequestRepository
{
    private const string HeaderColumns = """
        r.id, r.request_no, r.status, r.requester_id, coalesce(u.username, u.userid) AS requester_name, r.request_dt, r.need_dt,
        r.remarks, (SELECT count(*)::int FROM mm_purchase_request_line l WHERE l.company_id = r.company_id AND l.purchase_request_id = r.id) AS line_count,
        r.updated_at, r.created_at, r.created_by, r.updated_by
        """;

    private const string Search = $"""
        SELECT {HeaderColumns}
        FROM mm_purchase_request r LEFT JOIN sys_app_user u ON u.id = r.requester_id
        WHERE r.company_id = @CompanyId
          AND (@RequestNo::varchar IS NULL OR starts_with(r.request_no, @RequestNo))
          AND (@RequesterId::bigint IS NULL OR r.requester_id = @RequesterId)
          AND (@FromDt::date IS NULL OR r.request_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR r.request_dt <= @ToDt)
          AND (@Status::varchar IS NULL OR r.status = @Status)
        ORDER BY r.request_dt DESC, r.request_no DESC
        LIMIT @Limit
        """;

    private const string Find = $"""
        SELECT {HeaderColumns}
        FROM mm_purchase_request r LEFT JOIN sys_app_user u ON u.id = r.requester_id
        WHERE r.company_id = @CompanyId AND r.id = @Id
        """;

    private const string Lock = "SELECT id FROM mm_purchase_request WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.item_id, i.item_cd, i.item_name, i.unit, l.qty, l.warehouse_id, w.warehouse_name,
               l.vendor_id, v.v_name AS vendor_name, l.ordered_qty
        FROM mm_purchase_request_line l
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        LEFT JOIN bc_vendor v ON v.id = l.vendor_id
        WHERE l.company_id = @CompanyId AND l.purchase_request_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectUserExists =
        "SELECT EXISTS (SELECT 1 FROM sys_app_user WHERE company_id = @CompanyId AND id = @Id)";

    private const string SelectItemTypes =
        "SELECT id, type AS item_type FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids) AND type IS NOT NULL";

    private const string SelectUsableWarehouses =
        "SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND id = ANY(@Ids) AND use_yn";

    private const string SelectVendors = "SELECT id FROM bc_vendor WHERE company_id = @CompanyId AND id = ANY(@Ids)";

    private const string InsertHeader = """
        INSERT INTO mm_purchase_request (company_id, request_no, requester_id, request_dt, need_dt, status, remarks, created_by, updated_by)
        VALUES (@CompanyId, @RequestNo, @RequesterId, @RequestDt, @NeedDt, 'OP', @Remarks, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE mm_purchase_request
        SET requester_id = @RequesterId, request_dt = @RequestDt, need_dt = @NeedDt, remarks = @Remarks, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteMissingLines = """
        DELETE FROM mm_purchase_request_line WHERE company_id = @CompanyId AND purchase_request_id = @Id AND NOT (id = ANY(@KeepIds))
        """;

    // Kept lines are renumbered; moving them out of the way first keeps (purchase_request_id, seq) unique
    private const string MoveSeqAside =
        "UPDATE mm_purchase_request_line SET seq = -seq WHERE company_id = @CompanyId AND purchase_request_id = @Id";

    private const string UpdateLine = """
        UPDATE mm_purchase_request_line
        SET seq = @Seq, item_id = @ItemId, qty = @Qty, warehouse_id = @WarehouseId, vendor_id = @VendorId, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @LineId AND purchase_request_id = @Id
        """;

    private const string InsertLine = """
        INSERT INTO mm_purchase_request_line (company_id, purchase_request_id, seq, item_id, qty, warehouse_id, vendor_id, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @Qty, @WarehouseId, @VendorId, @User, @User)
        """;

    private const string SetStatus = """
        UPDATE mm_purchase_request SET status = @Status, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    // Lines go with the header (ON DELETE CASCADE)
    private const string Delete =
        "DELETE FROM mm_purchase_request WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    // MM-BR-554: the remaining quantity and vendor are checked again by the Domain on the rows read
    private const string SelectOpenLines = """
        SELECT l.id AS purchase_request_line_id, r.id AS purchase_request_id, r.request_no, r.status, l.seq, r.request_dt, r.need_dt,
               coalesce(u.username, u.userid) AS requester_name, l.item_id, i.item_cd, i.item_name, i.unit, l.qty, l.ordered_qty,
               l.warehouse_id, w.warehouse_name, l.vendor_id
        FROM mm_purchase_request_line l
        JOIN mm_purchase_request r ON r.id = l.purchase_request_id
        LEFT JOIN sys_app_user u ON u.id = r.requester_id
        LEFT JOIN bc_item i ON i.id = l.item_id
        LEFT JOIN bc_warehouse w ON w.id = l.warehouse_id
        WHERE l.company_id = @CompanyId AND r.company_id = @CompanyId
          AND r.status <> 'CL' AND l.qty > l.ordered_qty AND (l.vendor_id IS NULL OR l.vendor_id = @VendorId)
        ORDER BY r.request_dt, r.request_no, l.seq
        """;

    private const string LockRequests = """
        SELECT r.id FROM mm_purchase_request r
        WHERE r.company_id = @CompanyId
          AND r.id IN (SELECT l.purchase_request_id FROM mm_purchase_request_line l WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids))
        ORDER BY r.id
        FOR UPDATE
        """;

    private const string SelectLinkTargets = """
        SELECT l.id, r.id AS purchase_request_id, r.request_no, r.status, l.seq, l.item_id, l.qty, l.vendor_id
        FROM mm_purchase_request_line l JOIN mm_purchase_request r ON r.id = l.purchase_request_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
        """;

    // Migrated orders without a status read as approved (MM-BR-019)
    private const string SelectOrderLinks = """
        SELECT l.purchase_request_line_id AS request_line_id, l.purchase_order_id, coalesce(l.po_qty, 0) AS po_qty,
               coalesce(p.status, 'PO') AS po_status
        FROM mm_purchase_order_line l JOIN mm_purchase_order p ON p.id = l.purchase_order_id
        WHERE l.company_id = @CompanyId AND l.purchase_request_line_id = ANY(@Ids)
        """;

    private const string SetOrderedQty = """
        UPDATE mm_purchase_request_line SET ordered_qty = @OrderedQty WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SelectStatusInputs = """
        SELECT r.id AS purchase_request_id, r.status, l.ordered_qty
        FROM mm_purchase_request r JOIN mm_purchase_request_line l ON l.purchase_request_id = r.id
        WHERE r.company_id = @CompanyId
          AND r.id IN (SELECT x.purchase_request_id FROM mm_purchase_request_line x WHERE x.company_id = @CompanyId AND x.id = ANY(@Ids))
        """;

    private const string RecalculateStatus = "UPDATE mm_purchase_request SET status = @Status WHERE company_id = @CompanyId AND id = @Id";

    public async Task<IReadOnlyList<PurchaseRequestRow>> SearchAsync(
        PurchaseRequestSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<Row>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                RequestNo = string.IsNullOrWhiteSpace(query.RequestNo) ? null : query.RequestNo.Trim(),
                query.RequesterId,
                query.FromDt,
                query.ToDt,
                Status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status,
                Limit = limit,
            },
            transaction,
            cancellationToken))).Select(r => r.ToRow()).ToList();

    public async Task<PurchaseRequestRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToRow();
    }

    public async Task<IReadOnlyList<PurchaseRequestLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<PurchaseRequestLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))).AsList();

    public Task<bool> UserExistsAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectUserExists, companyId, new { Id = appUserId }, transaction, cancellationToken));

    public async Task<IReadOnlyDictionary<long, string>> FindItemTypesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long Id, string ItemType)>(CompanySql.Command(
            SelectItemTypes, companyId, new { Ids = itemIds.ToArray() }, transaction, cancellationToken)))
        .ToDictionary(r => r.Id, r => r.ItemType);

    public async Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
        IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectUsableWarehouses, companyId, new { Ids = warehouseIds.ToArray() }, transaction, cancellationToken)))
        .ToHashSet();

    public async Task<IReadOnlySet<long>> FindVendorsAsync(
        IReadOnlyCollection<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectVendors, companyId, new { Ids = vendorIds.ToArray() }, transaction, cancellationToken)))
        .ToHashSet();

    public async Task<long> InsertAsync(
        string requestNo, PurchaseRequestWrite request, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId, HeaderParameters(request.Header, user, new { RequestNo = requestNo }), transaction, cancellationToken));
        await InsertLinesAsync(id, request.Lines.Select((l, i) => (l, i + 1)), user, companyId, transaction, cancellationToken);
        return id;
    }

    public async Task<bool> UpdateAsync(
        long id, PurchaseRequestWrite request, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                UpdateHeader, companyId, HeaderParameters(request.Header, user, new { Id = id, UpdatedAt = updatedAt }),
                transaction, cancellationToken)) == 0)
        {
            return false;
        }
        var numbered = request.Lines.Select((l, i) => (Line: l, Seq: i + 1)).ToList();
        var kept = numbered.Where(l => l.Line.Id is not null).ToList();
        await connection.ExecuteAsync(CompanySql.Command(
            DeleteMissingLines, companyId, new { Id = id, KeepIds = kept.Select(l => l.Line.Id!.Value).ToArray() }, transaction, cancellationToken));
        await connection.ExecuteAsync(CompanySql.Command(MoveSeqAside, companyId, new { Id = id }, transaction, cancellationToken));
        foreach (var (line, seq) in kept)
        {
            // A line id of another request means the screen is stale
            if (await connection.ExecuteAsync(CompanySql.Command(
                    UpdateLine, companyId, LineParameters(id, line, seq, user), transaction, cancellationToken)) == 0)
            {
                return false;
            }
        }
        await InsertLinesAsync(id, numbered.Where(l => l.Line.Id is null), user, companyId, transaction, cancellationToken);
        return true;
    }

    public async Task<bool> SetStatusAsync(
        long id, string status, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetStatus, companyId, new { Id = id, Status = status, UpdatedAt = updatedAt, User = user }, transaction, cancellationToken)) == 1;

    public async Task<bool> DeleteAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;

    public async Task<IReadOnlyList<OpenPurchaseRequestLineRow>> FindOpenLinesAsync(
        long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<OpenPurchaseRequestLineRow>(CompanySql.Command(
            SelectOpenLines, companyId, new { VendorId = vendorId }, transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<PurchaseRequestLinkTarget>> LockLinkTargetsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var args = new { Ids = requestLineIds.ToArray() };
        await LockRequestsAsync(requestLineIds, companyId, transaction, cancellationToken);
        return (await transaction.Connection!.QueryAsync<PurchaseRequestLinkTarget>(CompanySql.Command(
            SelectLinkTargets, companyId, args, transaction, cancellationToken))).AsList();
    }

    public Task LockRequestsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            LockRequests, companyId, new { Ids = requestLineIds.ToArray() }, transaction, cancellationToken));

    public async Task<IReadOnlyList<PurchaseRequestOrderLink>> FindOrderLinksAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<PurchaseRequestOrderLink>(CompanySql.Command(
            SelectOrderLinks, companyId, new { Ids = requestLineIds.ToArray() }, transaction, cancellationToken))).AsList();

    public Task SetOrderedQtyAsync(
        IReadOnlyDictionary<long, decimal> orderedQtys, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            SetOrderedQty, companyId, orderedQtys.Select(o => new { Id = o.Key, OrderedQty = o.Value }), transaction, cancellationToken));

    public async Task<IReadOnlyList<PurchaseRequestStatusInput>> FindStatusInputsAsync(
        IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<PurchaseRequestStatusInput>(CompanySql.Command(
            SelectStatusInputs, companyId, new { Ids = requestLineIds.ToArray() }, transaction, cancellationToken))).AsList();

    public Task RecalculateStatusAsync(long id, string status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            RecalculateStatus, companyId, new { Id = id, Status = status }, transaction, cancellationToken));

    private static async Task InsertLinesAsync(
        long id, IEnumerable<(PurchaseRequestLineInput Line, int Seq)> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var (line, seq) in lines)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                InsertLine, companyId, LineParameters(id, line, seq, user), transaction, cancellationToken));
        }
    }

    private static DynamicParameters HeaderParameters(PurchaseRequestHeader h, string user, object keys)
    {
        var parameters = new DynamicParameters(new { h.RequesterId, h.RequestDt, h.NeedDt, h.Remarks, User = user });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    private static object LineParameters(long id, PurchaseRequestLineInput l, int seq, string user) => new
    {
        Id = id,
        LineId = l.Id,
        Seq = seq,
        l.ItemId,
        l.Qty,
        l.WarehouseId,
        l.VendorId,
        User = user,
    };

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string RequestNo, string Status, long RequesterId, string? RequesterName, DateOnly RequestDt, DateOnly NeedDt,
        string? Remarks, int LineCount, DateTime UpdatedAt, DateTime CreatedAt, string CreatedBy, string UpdatedBy)
    {
        public PurchaseRequestRow ToRow() => new(
            Id, RequestNo, Status, RequesterId, RequesterName, RequestDt, NeedDt, Remarks, LineCount, Utc(UpdatedAt), Utc(CreatedAt),
            CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
