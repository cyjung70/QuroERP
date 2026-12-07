using System.Data;
using Dapper;
using QuroErp.Application.Mm.UnplannedReceipts;
using QuroErp.Contracts.Mm.UnplannedReceipts;
using QuroErp.Domain.Mm.UnplannedReceipts;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.UnplannedReceipts;

/// <summary>Unplanned receipts of the signed-in company (MM-UC-005). An item, warehouse or receipt of another company is not found.</summary>
internal sealed class UnplannedReceiptRepository : IUnplannedReceiptRepository
{
    // LineCount and TotAmt come from the lines
    private const string SelectRows = """
        SELECT r.id, r.ur_no, r.ur_dt, r.dept, r.requestor, r.remarks, r.warehouse_id, w.warehouse_code,
               (SELECT count(*)::int FROM mm_unplanned_receipt_line l
                WHERE l.company_id = r.company_id AND l.unplanned_receipt_id = r.id) AS line_count,
               coalesce((SELECT sum(l.ur_amt) FROM mm_unplanned_receipt_line l
                         WHERE l.company_id = r.company_id AND l.unplanned_receipt_id = r.id), 0) AS tot_amt,
               r.updated_at, r.created_at, r.created_by, r.updated_by
        FROM mm_unplanned_receipt r
        JOIN bc_warehouse w ON w.id = r.warehouse_id
        WHERE r.company_id = @CompanyId
        """;

    private const string Search = SelectRows + """

          AND (@From::date IS NULL OR r.ur_dt >= @From)
          AND (@To::date IS NULL OR r.ur_dt <= @To)
          AND (@UrNo::varchar IS NULL OR r.ur_no LIKE @UrNo || '%')
          AND (@WarehouseId::bigint IS NULL OR r.warehouse_id = @WarehouseId)
          AND (@Dept::varchar IS NULL OR r.dept = @Dept)
        ORDER BY r.ur_dt DESC, r.id DESC
        LIMIT @Limit
        """;

    private const string FindById = SelectRows + "\n  AND r.id = @Id";

    private const string LockRow = "SELECT id FROM mm_unplanned_receipt WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    // OnHandQty: the item + line warehouse stock now (MM-BR-714, the sum of its keys)
    private const string SelectLines = """
        SELECT l.id, l.seq, l.item_id, i.item_cd, i.item_name, i.unit, l.warehouse_id, w.warehouse_code, l.location_id, c.location_code,
               l.lot_id, lot.lot_no, l.ur_qty, l.ur_amt,
               coalesce((SELECT sum(o.onhand_qty) FROM mm_onhand o
                         WHERE o.company_id = l.company_id AND o.item_id = l.item_id AND o.warehouse_id = l.warehouse_id), 0) AS on_hand_qty
        FROM mm_unplanned_receipt_line l
        JOIN bc_item i ON i.id = l.item_id
        JOIN bc_warehouse w ON w.id = l.warehouse_id
        JOIN bc_location c ON c.id = l.location_id
        JOIN mm_lot lot ON lot.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.unplanned_receipt_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectItems = """
        SELECT id, item_cd, item_name, unit, type, valid_flag FROM bc_item WHERE company_id = @CompanyId AND id = ANY(@Ids)
        """;

    private const string SelectItemsByCode = """
        SELECT id, item_cd, item_name, unit, type, valid_flag FROM bc_item WHERE company_id = @CompanyId AND item_cd = ANY(@Codes)
        """;

    private const string SelectWarehouses =
        "SELECT id, warehouse_code, use_yn AS in_use FROM bc_warehouse WHERE company_id = @CompanyId AND id = ANY(@Ids)";

    private const string SelectDefaultWarehouse = """
        SELECT coalesce(
            (SELECT w.id FROM sys_app_user u JOIN bc_warehouse w ON w.id = u.default_warehouse_id
             WHERE u.company_id = @CompanyId AND u.userid = @User AND w.company_id = @CompanyId AND w.use_yn
               AND w.warehouse_type <> 'CONSIGNMENT'),
            (SELECT id FROM bc_warehouse WHERE company_id = @CompanyId AND is_default))
        """;

    private const string Insert = """
        INSERT INTO mm_unplanned_receipt (company_id, ur_no, ur_dt, dept, requestor, remarks, warehouse_id, created_by, updated_by)
        VALUES (@CompanyId, @UrNo, @UrDt, @Dept, @Requestor, @Remarks, @WarehouseId, @User, @User)
        RETURNING id
        """;

    private const string Update = """
        UPDATE mm_unplanned_receipt
        SET ur_dt = @UrDt, dept = @Dept, requestor = @Requestor, remarks = @Remarks, warehouse_id = @WarehouseId,
            updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteLines = """
        DELETE FROM mm_unplanned_receipt_line WHERE company_id = @CompanyId AND unplanned_receipt_id = @Id AND id = ANY(@LineIds)
        """;

    // A line without a Location or Lot (a Kit line) keeps the '*' Location of its warehouse and the '*' Lot of its item (MM-BR-363)
    private const string InsertLine = """
        INSERT INTO mm_unplanned_receipt_line (company_id, unplanned_receipt_id, seq, item_id, ur_qty, ur_amt, warehouse_id, location_id,
                                               lot_id, created_by, updated_by)
        VALUES (@CompanyId, @ReceiptId, @Seq, @ItemId, @UrQty, @UrAmt, @WarehouseId,
                coalesce(@LocationId, (SELECT id FROM bc_location WHERE warehouse_id = @WarehouseId AND location_code = '*')),
                coalesce(@LotId, (SELECT id FROM mm_lot WHERE company_id = @CompanyId AND item_id = @ItemId AND lot_no = '*')),
                @User, @User)
        """;

    private const string Delete = "DELETE FROM mm_unplanned_receipt WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    private const string SelectOpenMovements = """
        SELECT m.id
        FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.ref_key = @RefKey AND m.mov_type = 'UR'
          AND (@AllLines OR m.ref_seq = ANY(@Seqs))
          AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    public async Task<IReadOnlyList<UnplannedReceiptRow>> SearchAsync(
        UnplannedReceiptFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rows = await transaction.Connection!.QueryAsync<StoredRow>(CompanySql.Command(
            Search, companyId, new { filter.From, filter.To, filter.UrNo, filter.WarehouseId, filter.Dept, filter.Limit },
            transaction, cancellationToken));
        return [.. rows.Select(r => r.ToRow())];
    }

    public async Task<UnplannedReceiptRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate && await transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
                LockRow, companyId, new { Id = id }, transaction, cancellationToken)) is null)
        {
            return null;
        }
        return (await transaction.Connection!.QuerySingleOrDefaultAsync<StoredRow>(CompanySql.Command(
            FindById, companyId, new { Id = id }, transaction, cancellationToken)))?.ToRow();
    }

    public async Task<IReadOnlyList<UnplannedReceiptLineDto>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<UnplannedReceiptLineDto>(CompanySql.Command(
            SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<UnplannedReceiptItemRow>(CompanySql.Command(
                SelectItems, companyId, new { Ids = ids.ToArray() }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<UnplannedReceiptItemRow>> FindItemsByCodeAsync(
        IReadOnlyCollection<string> itemCds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        itemCds.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<UnplannedReceiptItemRow>(CompanySql.Command(
                SelectItemsByCode, companyId, new { Codes = itemCds.ToArray() }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<UnplannedReceiptWarehouse>> FindWarehousesAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<UnplannedReceiptWarehouse>(CompanySql.Command(
                SelectWarehouses, companyId, new { Ids = ids.Distinct().ToArray() }, transaction, cancellationToken))];

    public Task<long?> FindDefaultWarehouseAsync(
        string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long?>(
            CompanySql.Command(SelectDefaultWarehouse, companyId, new { User = user }, transaction, cancellationToken));

    public Task<long> InsertAsync(
        string urNo, UnplannedReceiptHeader header, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            Insert,
            companyId,
            new
            {
                UrNo = urNo,
                header.UrDt,
                header.Dept,
                header.Requestor,
                header.Remarks,
                header.WarehouseId,
                User = user,
            },
            transaction,
            cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, UnplannedReceiptHeader header, IReadOnlyCollection<long> deletedLineIds, DateTimeOffset updatedAt, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var updated = await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new
            {
                Id = id,
                header.UrDt,
                header.Dept,
                header.Requestor,
                header.Remarks,
                header.WarehouseId,
                UpdatedAt = updatedAt,
                User = user,
            },
            transaction,
            cancellationToken));
        if (updated != 1)
        {
            return false;
        }
        if (deletedLineIds.Count > 0)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                DeleteLines, companyId, new { Id = id, LineIds = deletedLineIds.ToArray() }, transaction, cancellationToken));
        }
        return true;
    }

    public Task InsertLinesAsync(
        long id, IReadOnlyList<NewUnplannedReceiptLine> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            InsertLine,
            companyId,
            lines.Select(l => new
            {
                ReceiptId = id,
                l.Seq,
                l.ItemId,
                l.UrQty,
                l.UrAmt,
                l.WarehouseId,
                l.LocationId,
                l.LotId,
                User = user,
            }),
            transaction,
            cancellationToken));

    public async Task<bool> DeleteAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string urNo, IReadOnlyCollection<int>? seqs, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { RefKey = urNo, AllLines = seqs is null, Seqs = (seqs ?? []).ToArray() },
            transaction, cancellationToken))];

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record StoredRow(
        long Id, string UrNo, DateOnly UrDt, string? Dept, string? Requestor, string? Remarks, long WarehouseId, string WarehouseCode,
        int LineCount, decimal TotAmt, DateTime UpdatedAt, DateTime CreatedAt, string CreatedBy, string UpdatedBy)
    {
        public UnplannedReceiptRow ToRow() =>
            new(Id, UrNo, UrDt, Dept, Requestor, Remarks, WarehouseId, WarehouseCode, LineCount, TotAmt, Utc(UpdatedAt), Utc(CreatedAt),
                CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime at) => new(DateTime.SpecifyKind(at, DateTimeKind.Utc));
    }
}
