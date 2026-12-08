using System.Data;
using Dapper;
using QuroErp.Application.Mm.StockCounts;
using QuroErp.Contracts.Mm.StockCounts;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.StockCounts;

/// <summary>Stock counts of the signed-in company and the book stock they are counted against (MM-UC-006).</summary>
internal sealed class StockCountRepository : IStockCountRepository
{
    // LineCount and DifAmt come from the lines
    private const string SelectRows = """
        SELECT s.id, s.ct_no, s.ct_dt, s.warehouse_id, w.warehouse_code,
               (SELECT count(*)::int FROM mm_stock_count_line l
                WHERE l.company_id = s.company_id AND l.stock_count_id = s.id) AS line_count,
               coalesce((SELECT sum(l.dif_amt) FROM mm_stock_count_line l
                         WHERE l.company_id = s.company_id AND l.stock_count_id = s.id), 0) AS dif_amt,
               s.remarks, s.updated_at
        FROM mm_stock_count s
        JOIN bc_warehouse w ON w.id = s.warehouse_id
        WHERE s.company_id = @CompanyId
        """;

    private const string Search = SelectRows + """

          AND (@From::date IS NULL OR s.ct_dt >= @From)
          AND (@To::date IS NULL OR s.ct_dt <= @To)
          AND (@CtNo::varchar IS NULL OR s.ct_no LIKE @CtNo || '%')
          AND (@WarehouseId::bigint IS NULL OR s.warehouse_id = @WarehouseId)
        ORDER BY s.ct_dt DESC, s.id DESC
        LIMIT @Limit
        """;

    private const string FindById = SelectRows + "\n  AND s.id = @Id";

    private const string LockRow = "SELECT id FROM mm_stock_count WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.item_id, i.item_cd, i.item_name, i.unit, l.location_id, c.location_code, l.lot_id, lot.lot_no,
               l.old_qty, l.old_amt, l.new_qty, l.new_amt, l.dif_qty, l.dif_amt, l.prc
        FROM mm_stock_count_line l
        JOIN bc_item i ON i.id = l.item_id
        JOIN bc_location c ON c.id = l.location_id
        JOIN mm_lot lot ON lot.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.stock_count_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectWarehouse =
        "SELECT id, warehouse_code, use_yn AS in_use FROM bc_warehouse WHERE company_id = @CompanyId AND id = @Id";

    // MM-BR-302: the key's stock now less what moved after the count date, as the stock suggestion reads a balance at a date
    private const string BookQty = """
        coalesce((SELECT o.onhand_qty FROM mm_onhand o
                  WHERE o.company_id = @CompanyId AND o.item_id = KEY.item_id AND o.warehouse_id = @WarehouseId
                    AND o.location_id = KEY.location_id AND o.lot_id = KEY.lot_id), 0)
        - coalesce((SELECT sum(m.qty) FROM mm_goods_movement m
                    WHERE m.company_id = @CompanyId AND m.item_id = KEY.item_id AND m.warehouse_id = @WarehouseId
                      AND m.location_id = KEY.location_id AND m.lot_id = KEY.lot_id AND m.document_dt > @CtDt), 0)
        """;

    // MM-BR-302: the amounts the key's movements carried up to the count date
    private const string BookAmt = """
        coalesce((SELECT sum(m.amount) FROM mm_goods_movement m
                  WHERE m.company_id = @CompanyId AND m.item_id = KEY.item_id AND m.warehouse_id = @WarehouseId
                    AND m.location_id = KEY.location_id AND m.lot_id = KEY.lot_id AND m.document_dt <= @CtDt), 0)
        """;

    private static readonly string SelectBook = $"""
        SELECT k.item_id, k.location_id, k.lot_id, {Of(BookQty, "k")} AS qty, {Of(BookAmt, "k")} AS amt
        FROM unnest(@ItemIds::bigint[], @LocationIds::bigint[], @LotIds::bigint[]) AS k (item_id, location_id, lot_id)
        """;

    // MM-BR-301: the keys of the warehouse with a book qty, then every countable item of the filter with those keys, or '*', '*'
    private static readonly string SelectSheet = $"""
        WITH held AS (
          SELECT b.item_id, b.location_id, b.lot_id, b.qty
          FROM (
            SELECT x.item_id, x.location_id, x.lot_id, {Of(BookQty, "x")} AS qty
            FROM mm_onhand x
            WHERE x.company_id = @CompanyId AND x.warehouse_id = @WarehouseId
          ) b
          WHERE b.qty <> 0
        ),
        keyed AS (
          SELECT i.id AS item_id, i.item_cd, i.item_name, i.unit,
                 coalesce(h.location_id, (SELECT s.id FROM bc_location s
                                          WHERE s.company_id = @CompanyId AND s.warehouse_id = @WarehouseId AND s.location_code = '*'))
                     AS location_id,
                 coalesce(h.lot_id, (SELECT s.id FROM mm_lot s WHERE s.company_id = @CompanyId AND s.item_id = i.id AND s.lot_no = '*'))
                     AS lot_id,
                 coalesce(h.qty, 0) AS old_qty
          FROM bc_item i
          LEFT JOIN held h ON h.item_id = i.id
          WHERE i.company_id = @CompanyId AND coalesce(i.type, '') NOT IN ('SERVICE', 'KIT')
            AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
            AND (@ItemId::bigint IS NULL OR i.id = @ItemId)
            AND (@ValidFlag::varchar IS NULL OR i.valid_flag = @ValidFlag)
        )
        SELECT k.item_id, k.item_cd, k.item_name, k.unit, k.location_id, c.location_code, k.lot_id, l.lot_no, k.old_qty,
               {Of(BookAmt, "k")} AS old_amt
        FROM keyed k
        JOIN bc_location c ON c.id = k.location_id
        JOIN mm_lot l ON l.id = k.lot_id
        ORDER BY k.item_cd, c.location_code, l.lot_no
        """;

    private const string Insert = """
        INSERT INTO mm_stock_count (company_id, ct_no, ct_dt, warehouse_id, remarks, created_by, updated_by)
        VALUES (@CompanyId, @CtNo, @CtDt, @WarehouseId, @Remarks, @User, @User)
        RETURNING id
        """;

    private const string InsertLine = """
        INSERT INTO mm_stock_count_line (company_id, stock_count_id, seq, item_id, location_id, lot_id, old_qty, old_amt, new_qty, new_amt,
                                         dif_qty, dif_amt, prc, created_by, updated_by)
        VALUES (@CompanyId, @StockCountId, @Seq, @ItemId, @LocationId, @LotId, @OldQty, @OldAmt, @NewQty, @NewAmt, @DifQty, @DifAmt, @Prc,
                @User, @User)
        """;

    private const string UpdateRemarks = """
        UPDATE mm_stock_count SET remarks = @Remarks, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string Delete = "DELETE FROM mm_stock_count WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    private const string SelectOpenMovements = """
        SELECT m.id
        FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.ref_key = @RefKey
          AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    public async Task<IReadOnlyList<StockCountRow>> SearchAsync(
        StockCountFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rows = await transaction.Connection!.QueryAsync<StoredRow>(CompanySql.Command(
            Search, companyId, new { filter.From, filter.To, filter.CtNo, filter.WarehouseId, filter.Limit }, transaction, cancellationToken));
        return [.. rows.Select(r => r.ToRow())];
    }

    public async Task<StockCountRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate && await transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
                LockRow, companyId, new { Id = id }, transaction, cancellationToken)) is null)
        {
            return null;
        }
        return (await transaction.Connection!.QuerySingleOrDefaultAsync<StoredRow>(CompanySql.Command(
            FindById, companyId, new { Id = id }, transaction, cancellationToken)))?.ToRow();
    }

    public async Task<IReadOnlyList<StockCountLineDto>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<StockCountLineDto>(CompanySql.Command(
            SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public Task<StockCountWarehouse?> FindWarehouseAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<StockCountWarehouse?>(CompanySql.Command(
            SelectWarehouse, companyId, new { Id = id }, transaction, cancellationToken));

    public async Task<IReadOnlyList<StockCountSheetLineDto>> FindSheetAsync(
        StockCountSheetFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<StockCountSheetLineDto>(CompanySql.Command(
            SelectSheet, companyId, new { filter.WarehouseId, filter.CtDt, filter.ItemClass, filter.ItemId, filter.ValidFlag },
            transaction, cancellationToken))];

    public async Task<IReadOnlyList<StockCountBook>> FindBookAsync(
        long warehouseId, DateOnly ctDt, IReadOnlyCollection<(long ItemId, long LocationId, long LotId)> keys, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken) =>
        keys.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<StockCountBook>(CompanySql.Command(
                SelectBook,
                companyId,
                new
                {
                    WarehouseId = warehouseId,
                    CtDt = ctDt,
                    ItemIds = keys.Select(k => k.ItemId).ToArray(),
                    LocationIds = keys.Select(k => k.LocationId).ToArray(),
                    LotIds = keys.Select(k => k.LotId).ToArray(),
                },
                transaction,
                cancellationToken))];

    public Task<long> InsertAsync(
        string ctNo, StockCountHeader header, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            Insert,
            companyId,
            new { CtNo = ctNo, header.CtDt, header.WarehouseId, header.Remarks, User = user },
            transaction,
            cancellationToken));

    public Task InsertLinesAsync(
        long id, IReadOnlyList<NewStockCountLine> lines, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            InsertLine,
            companyId,
            lines.Select(l => new
            {
                StockCountId = id,
                l.Seq,
                l.ItemId,
                l.LocationId,
                l.LotId,
                l.OldQty,
                l.OldAmt,
                l.NewQty,
                l.NewAmt,
                l.DifQty,
                l.DifAmt,
                l.Prc,
                User = user,
            }),
            transaction,
            cancellationToken));

    public async Task<bool> UpdateRemarksAsync(
        long id, string? remarks, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateRemarks, companyId, new { Id = id, Remarks = remarks, UpdatedAt = updatedAt, User = user }, transaction, cancellationToken)) == 1;

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string ctNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { RefKey = ctNo }, transaction, cancellationToken))];

    // The book SQL reads the key of the row KEY names; the alias must not be o or m, which the SQL uses itself
    private static string Of(string sql, string alias) => sql.Replace("KEY.", alias + ".", StringComparison.Ordinal);

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record StoredRow(
        long Id, string CtNo, DateOnly CtDt, long WarehouseId, string WarehouseCode, int LineCount, decimal DifAmt, string? Remarks,
        DateTime UpdatedAt)
    {
        public StockCountRow ToRow() =>
            new(Id, CtNo, CtDt, WarehouseId, WarehouseCode, LineCount, DifAmt, Remarks,
                new DateTimeOffset(DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc)));
    }
}
