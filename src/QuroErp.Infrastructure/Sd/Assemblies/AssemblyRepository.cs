using System.Data;
using Dapper;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Application.Sd.Assemblies;
using QuroErp.Contracts.Sd.Assemblies;

namespace QuroErp.Infrastructure.Sd.Assemblies;

/// <summary>
/// Set assemblies and disassemblies of the signed-in company (TASK-CORE-100): items, warehouses and the source assembly are the
/// company's, and every new row gets the company.
/// </summary>
internal sealed class AssemblyRepository : IAssemblyRepository
{
    // Amt is the sum of the lines; QtyLeft is the assembly qty minus its open disassemblies, 0 for anything else
    private const string SelectRows = """
        SELECT a.id, a.assembly_no, a.assembly_kind AS kind, a.assembly_dt, a.set_item_id, i.item_cd AS set_item_cd,
               i.item_name AS set_item_name, a.qty, a.warehouse_id, w.warehouse_code, a.location_id, loc.location_code,
               a.set_lot_id, lot.lot_no AS set_lot_no, a.source_assembly_id, s.assembly_no AS source_assembly_no, a.status,
               coalesce((SELECT sum(l.amt) FROM mm_assembly_line l WHERE l.company_id = a.company_id AND l.assembly_id = a.id), 0) AS amt,
               CASE WHEN a.assembly_kind = 'ASSEMBLE' AND a.status = 'OP'
                    THEN a.qty - coalesce((SELECT sum(d.qty) FROM mm_assembly d
                                           WHERE d.company_id = a.company_id AND d.source_assembly_id = a.id AND d.status = 'OP'), 0)
                    ELSE 0 END AS qty_left,
               a.remarks, a.updated_at
        FROM mm_assembly a
        JOIN bc_item i ON i.id = a.set_item_id
        JOIN bc_warehouse w ON w.id = a.warehouse_id
        JOIN bc_location loc ON loc.id = a.location_id
        LEFT JOIN mm_lot lot ON lot.id = a.set_lot_id
        LEFT JOIN mm_assembly s ON s.id = a.source_assembly_id
        WHERE a.company_id = @CompanyId
        """;

    private const string Search = SelectRows + """

          AND (@From::date IS NULL OR a.assembly_dt >= @From)
          AND (@To::date IS NULL OR a.assembly_dt <= @To)
          AND (@SetItemId::bigint IS NULL OR a.set_item_id = @SetItemId)
          AND (@Kind::varchar IS NULL OR a.assembly_kind = @Kind)
        ORDER BY a.assembly_dt DESC, a.id DESC
        LIMIT @Limit
        """;

    private const string FindById = SelectRows + "\n  AND a.id = @Id";

    private const string LockRow = "SELECT id FROM mm_assembly WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.seq, l.item_id, i.item_cd, i.item_name, l.qty, l.location_id, loc.location_code, l.lot_id, lot.lot_no, l.prc, l.amt
        FROM mm_assembly_line l
        JOIN bc_item i ON i.id = l.item_id
        JOIN bc_location loc ON loc.id = l.location_id
        JOIN mm_lot lot ON lot.id = l.lot_id
        WHERE l.company_id = @CompanyId AND l.assembly_id = @Id
        ORDER BY l.seq
        """;

    private const string SelectItems = """
        SELECT id, item_cd, item_name, type, coalesce(valid_flag, 'Y') <> 'N' AS in_use, coalesce(mvg_cost, 0) AS moving_average_cost
        FROM bc_item
        WHERE company_id = @CompanyId AND id = ANY(@Ids)
        """;

    private const string SelectWarehouseCode = "SELECT warehouse_code FROM bc_warehouse WHERE company_id = @CompanyId AND id = @Id";

    private const string Insert = """
        INSERT INTO mm_assembly (company_id, assembly_no, assembly_kind, assembly_dt, set_item_id, qty, warehouse_id, location_id, set_lot_id,
                                 source_assembly_id, status, remarks, created_by, updated_by)
        VALUES (@CompanyId, @AssemblyNo, @Kind, @AssemblyDt, @SetItemId, @Qty, @WarehouseId, @LocationId, @SetLotId, @SourceAssemblyId, 'OP',
                @Remarks, @User, @User)
        RETURNING id
        """;

    private const string SetSetLot = """
        UPDATE mm_assembly SET set_lot_id = @SetLotId, updated_at = now(), updated_by = @User WHERE company_id = @CompanyId AND id = @Id;
        UPDATE mm_lot SET assembly_id = @Id, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @SetLotId AND @MadeByAssembly;
        """;

    private const string InsertLine = """
        INSERT INTO mm_assembly_line (company_id, assembly_id, seq, item_id, qty, warehouse_id, location_id, lot_id, prc, amt, created_by,
                                      updated_by)
        VALUES (@CompanyId, @AssemblyId, @Seq, @ItemId, @Qty, @WarehouseId, @LocationId, @LotId, @Prc, @Amt, @User, @User)
        """;

    private const string InsertLotLink = """
        INSERT INTO mm_lot_link (company_id, set_lot_id, component_lot_id, assembly_id, qty, created_by, updated_by)
        VALUES (@CompanyId, @SetLotId, @ComponentLotId, @AssemblyId, @Qty, @User, @User)
        """;

    private const string SelectReturned = """
        SELECT l.item_id, sum(l.qty) AS qty
        FROM mm_assembly d
        JOIN mm_assembly_line l ON l.assembly_id = d.id
        WHERE d.company_id = @CompanyId AND d.source_assembly_id = @Id AND d.status = 'OP'
        GROUP BY l.item_id
        """;

    private const string SelectOpenMovements = """
        SELECT m.id
        FROM mm_goods_movement m
        WHERE m.company_id = @CompanyId AND m.ref_key = @RefKey
          AND m.parent_movement_id IS NULL
          AND NOT EXISTS (SELECT 1 FROM mm_goods_movement r WHERE r.parent_movement_id = m.id)
        ORDER BY m.id
        """;

    private const string Void =
        "UPDATE mm_assembly SET status = 'VO', updated_at = now(), updated_by = @User WHERE company_id = @CompanyId AND id = @Id";

    public async Task<IReadOnlyList<AssemblyRow>> SearchAsync(
        AssemblyFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var rows = await transaction.Connection!.QueryAsync<StoredRow>(CompanySql.Command(
            Search, companyId, new { filter.From, filter.To, filter.SetItemId, filter.Kind, filter.Limit },
            transaction, cancellationToken));
        return [.. rows.Select(r => r.ToRow())];
    }

    public async Task<AssemblyRow?> FindAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QuerySingleOrDefaultAsync<StoredRow>(CompanySql.Command(
            FindById, companyId, new { Id = id }, transaction, cancellationToken)))?.ToRow();

    public async Task<AssemblyRow?> LockAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var locked = await transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
            LockRow, companyId, new { Id = id }, transaction, cancellationToken));
        return locked is null ? null : await FindAsync(id, companyId, transaction, cancellationToken);
    }

    public async Task<IReadOnlyList<AssemblyLineDto>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<AssemblyLineDto>(CompanySql.Command(
            SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<AssemblyItem>> FindItemsAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<AssemblyItem>(CompanySql.Command(
            SelectItems, companyId, new { Ids = itemIds.ToArray() }, transaction, cancellationToken))];

    public Task<string?> FindWarehouseCodeAsync(
        long warehouseId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<string?>(CompanySql.Command(
            SelectWarehouseCode, companyId, new { Id = warehouseId }, transaction, cancellationToken));

    public Task<long> InsertAsync(
        NewAssembly assembly, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            Insert,
            companyId,
            new
            {
                assembly.AssemblyNo,
                assembly.Kind,
                assembly.AssemblyDt,
                assembly.SetItemId,
                assembly.Qty,
                assembly.WarehouseId,
                assembly.LocationId,
                assembly.SetLotId,
                assembly.SourceAssemblyId,
                assembly.Remarks,
                User = user,
            },
            transaction,
            cancellationToken));

    public Task SetSetLotAsync(
        long id, long setLotId, bool madeByAssembly, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            SetSetLot, companyId, new { Id = id, SetLotId = setLotId, MadeByAssembly = madeByAssembly, User = user },
            transaction, cancellationToken));

    public Task InsertLinesAsync(
        long id, IReadOnlyList<NewAssemblyLine> lines, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            InsertLine,
            companyId,
            lines.Select(l => new { AssemblyId = id, l.Seq, l.ItemId, l.Qty, l.WarehouseId, l.LocationId, l.LotId, l.Prc, l.Amt, User = user }),
            transaction,
            cancellationToken));

    public Task InsertLotLinksAsync(
        long id, IReadOnlyList<NewLotLink> links, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            InsertLotLink,
            companyId,
            links.Select(l => new { l.SetLotId, l.ComponentLotId, AssemblyId = id, l.Qty, User = user }),
            transaction,
            cancellationToken));

    public async Task<IReadOnlyDictionary<long, decimal>> FindReturnedQtyAsync(
        long assemblyId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<(long ItemId, decimal Qty)>(CompanySql.Command(
            SelectReturned, companyId, new { Id = assemblyId }, transaction, cancellationToken)))
        .ToDictionary(r => r.ItemId, r => r.Qty);

    public async Task<IReadOnlyList<long>> FindOpenMovementIdsAsync(
        string assemblyNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<long>(CompanySql.Command(
            SelectOpenMovements, companyId, new { RefKey = assemblyNo }, transaction, cancellationToken))];

    public Task VoidAsync(long id, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Void, companyId, new { Id = id, User = user }, transaction, cancellationToken));

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record StoredRow(
        long Id, string AssemblyNo, string Kind, DateOnly AssemblyDt, long SetItemId, string SetItemCd, string? SetItemName, decimal Qty,
        long WarehouseId, string WarehouseCode, long LocationId, string LocationCode, long? SetLotId, string? SetLotNo,
        long? SourceAssemblyId, string? SourceAssemblyNo, string Status, decimal Amt, decimal QtyLeft, string? Remarks, DateTime UpdatedAt)
    {
        public AssemblyRow ToRow() =>
            new(Id, AssemblyNo, Kind, AssemblyDt, SetItemId, SetItemCd, SetItemName, Qty, WarehouseId, WarehouseCode, LocationId, LocationCode,
                SetLotId, SetLotNo, SourceAssemblyId, SourceAssemblyNo, Status, Amt, QtyLeft, Remarks,
                new DateTimeOffset(DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc)));
    }
}
