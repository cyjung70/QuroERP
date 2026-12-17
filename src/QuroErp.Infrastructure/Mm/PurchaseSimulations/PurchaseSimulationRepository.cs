using System.Data;
using Dapper;
using QuroErp.Application.Mm.PurchaseSimulations;
using QuroErp.Contracts.Mm.PurchaseSimulations;
using QuroErp.Domain.Mm.PurchaseOrders;
using QuroErp.Domain.Mm.PurchaseSimulations;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.PurchaseSimulations;

/// <summary>
/// Purchase simulations of the signed-in company (MM-UC-002). Items, invoices and orders are read in the company, so another
/// company's rows never count.
/// </summary>
internal sealed class PurchaseSimulationRepository : IPurchaseSimulationRepository
{
    // MM-BR-501: stock items (not Service, Kit or Set); a filter reads items with a reorder point above 0, ids read those items
    private const string SelectItems = """
        SELECT i.id AS item_id, i.item_cd, i.item_name, i.class AS item_class, coalesce(i.reorder_point, 0) AS reorder_point,
               coalesce(i.onhand_qty, 0) AS onhand_qty
        FROM bc_item i
        WHERE i.company_id = @CompanyId
          AND i.type IS NOT NULL AND NOT (i.type = ANY(@ExcludedTypes))
          AND (CASE WHEN @ItemIds::bigint[] IS NULL
                    THEN i.reorder_point > 0
                         AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
                         AND (@ItemCd::varchar IS NULL OR starts_with(i.item_cd, @ItemCd))
                         AND (@ValidFlag::varchar IS NULL OR coalesce(i.valid_flag, 'Y') = @ValidFlag)
                    ELSE i.id = ANY(@ItemIds) END)
        ORDER BY coalesce(i.class, ''), i.item_cd
        """;

    // MM-BR-502: invoice lines by date, type and status; a migrated invoice without a date counts from its creation
    private const string SelectSales = """
        SELECT l.item_id, coalesce(d.dn_dt, d.created_at::date) AS dn_dt, d.type, d.status, sum(coalesce(l.dn_qty, 0)) AS dn_qty
        FROM sd_sales_invoice_line l
        JOIN sd_sales_invoice d ON d.id = l.sales_invoice_id AND d.company_id = l.company_id
        WHERE l.company_id = @CompanyId
          AND l.item_id = ANY(@Ids)
          AND coalesce(d.dn_dt, d.created_at::date) BETWEEN @From AND @To
        GROUP BY l.item_id, coalesce(d.dn_dt, d.created_at::date), d.type, d.status
        """;

    // MM-BR-503: lines of the sales orders that are not closed
    private const string SelectOpenSalesOrderLines = """
        SELECT l.item_id, coalesce(l.so_qty, 0) AS ordered_qty, coalesce(l.ship_qty, 0) AS done_qty
        FROM sd_sales_order_line l
        JOIN sd_sales_order o ON o.id = l.sales_order_id AND o.company_id = l.company_id
        WHERE l.company_id = @CompanyId
          AND l.item_id = ANY(@Ids)
          AND o.confirm_status = 'CF'
          AND coalesce(o.status, '') <> @Closed
        """;

    // MM-BR-504: lines of the purchase orders that can still be received, with the quantity received on each
    private const string SelectOpenPurchaseOrderLines = """
        SELECT l.item_id, coalesce(l.po_qty, 0) AS ordered_qty,
               coalesce((SELECT sum(g.gr_qty) FROM mm_goods_receipt_line g
                         WHERE g.company_id = l.company_id AND g.purchase_order_line_id = l.id), 0) AS done_qty
        FROM mm_purchase_order_line l
        JOIN mm_purchase_order p ON p.id = l.purchase_order_id AND p.company_id = l.company_id
        WHERE l.company_id = @CompanyId
          AND l.item_id = ANY(@Ids)
          AND NOT (coalesce(p.status, @Approved) = ANY(@ClosedStatuses))
        """;

    private const string HeaderColumns = """
        s.id, s.ps_no, s.ps_dt, s.remarks,
        (SELECT count(*) FROM mm_purchase_simulation_line l WHERE l.company_id = s.company_id AND l.purchase_simulation_id = s.id)::int AS line_count,
        s.updated_at, s.created_at, s.created_by, s.updated_by
        """;

    private const string Search = $"""
        SELECT {HeaderColumns}
        FROM mm_purchase_simulation s
        WHERE s.company_id = @CompanyId
          AND (@PsNo::varchar IS NULL OR starts_with(s.ps_no, @PsNo))
          AND (@FromDt::date IS NULL OR s.ps_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR s.ps_dt <= @ToDt)
          AND (@Remarks::varchar IS NULL OR strpos(upper(coalesce(s.remarks, '')), upper(@Remarks)) > 0)
        ORDER BY s.ps_dt DESC, s.ps_no DESC
        LIMIT @Limit
        """;

    private const string Find = $"""
        SELECT {HeaderColumns}
        FROM mm_purchase_simulation s
        WHERE s.company_id = @CompanyId AND s.id = @Id
        """;

    private const string Lock = "SELECT id FROM mm_purchase_simulation WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.item_id, i.item_cd, i.item_name, coalesce(l.m2_qty, 0) AS m2_qty, coalesce(l.m1_qty, 0) AS m1_qty,
               coalesce(l.m0_qty, 0) AS m0_qty, coalesce(l.open_so_qty, 0) AS open_so_qty, l.open_po_qty, coalesce(l.rop_qty, 0) AS rop_qty,
               coalesce(l.onhand_qty, 0) AS onhand_qty, l.estimated_po_qty, l.order_qty
        FROM mm_purchase_simulation_line l
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = l.company_id
        WHERE l.company_id = @CompanyId AND l.purchase_simulation_id = @Id
        ORDER BY l.seq
        """;

    private const string InsertHeader = """
        INSERT INTO mm_purchase_simulation (company_id, ps_no, ps_dt, remarks, created_by, updated_by)
        VALUES (@CompanyId, @PsNo, @PsDt, @Remarks, @User, @User)
        RETURNING id
        """;

    // rop_qty keeps the base quantity after the offset (MM-BR-505, MM-BR-510)
    private const string InsertLine = """
        INSERT INTO mm_purchase_simulation_line (company_id, purchase_simulation_id, seq, item_id, m2_qty, m1_qty, m0_qty, open_so_qty,
                                                 open_po_qty, rop_qty, onhand_qty, estimated_po_qty, order_qty, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @M2Qty, @M1Qty, @M0Qty, @OpenSoQty, @OpenPoQty, @RopQty, @OnhandQty, @EstimatedPoQty,
                @OrderQty, @User, @User)
        """;

    private const string UpdateHeader = """
        UPDATE mm_purchase_simulation
        SET remarks = @Remarks, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteMissingLines = """
        DELETE FROM mm_purchase_simulation_line
        WHERE company_id = @CompanyId AND purchase_simulation_id = @Id AND NOT (id = ANY(@KeepIds))
        """;

    // MM-BR-512: only the order quantity changes; the calculated values stay as saved
    private const string UpdateLine = """
        UPDATE mm_purchase_simulation_line
        SET order_qty = @OrderQty, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND purchase_simulation_id = @Id AND id = @LineId AND order_qty IS DISTINCT FROM @OrderQty
        """;

    private const string DeleteLines = "DELETE FROM mm_purchase_simulation_line WHERE company_id = @CompanyId AND purchase_simulation_id = @Id";

    private const string Delete = "DELETE FROM mm_purchase_simulation WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    public async Task<IReadOnlyList<SimulationItem>> FindItemsAsync(
        SimulationItemFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SimulationItem>(CompanySql.Command(
            SelectItems,
            companyId,
            new
            {
                ExcludedTypes = PurchaseSimulationRules.ExcludedItemTypes.ToArray(),
                ItemIds = filter.ItemIds?.ToArray(),
                filter.ItemClass,
                ItemCd = filter.ItemCdPrefix,
                filter.ValidFlag,
            },
            transaction,
            cancellationToken))];

    public async Task<IReadOnlyList<SimulationSale>> FindSalesAsync(
        IReadOnlyCollection<long> itemIds, DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SimulationSale>(CompanySql.Command(
            SelectSales, companyId, new { Ids = itemIds.ToArray(), From = fromDt, To = toDt }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<SimulationOpenLine>> FindOpenSalesOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SimulationOpenLine>(CompanySql.Command(
            SelectOpenSalesOrderLines, companyId, new { Ids = itemIds.ToArray(), Closed = SalesOrderStatus.Closed }, transaction, cancellationToken))];

    // Fully received (CL), closed by hand (MC) and cancelled (CN) orders take no more receipts
    public async Task<IReadOnlyList<SimulationOpenLine>> FindOpenPurchaseOrderLinesAsync(
        IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SimulationOpenLine>(CompanySql.Command(
            SelectOpenPurchaseOrderLines,
            companyId,
            new
            {
                Ids = itemIds.ToArray(),
                Approved = PoStatusCode.Approved,
                ClosedStatuses = new[] { PoStatusCode.Received, PoStatusCode.Closed, PoStatusCode.Cancelled },
            },
            transaction,
            cancellationToken))];

    public async Task<IReadOnlyList<PurchaseSimulationRow>> SearchAsync(
        PurchaseSimulationSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<Row>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                PsNo = string.IsNullOrWhiteSpace(query.PsNo) ? null : query.PsNo.Trim().ToUpperInvariant(),
                query.FromDt,
                query.ToDt,
                Remarks = string.IsNullOrWhiteSpace(query.Remarks) ? null : query.Remarks.Trim(),
                Limit = limit,
            },
            transaction,
            cancellationToken))).Select(r => r.ToPurchaseSimulationRow())];

    public async Task<PurchaseSimulationRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToPurchaseSimulationRow();
    }

    public async Task<IReadOnlyList<PurchaseSimulationLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<PurchaseSimulationLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public async Task<long> InsertAsync(
        string psNo, DateOnly psDt, string? remarks, IReadOnlyList<PurchaseSimulationLineWrite> lines, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId, new { PsNo = psNo, PsDt = psDt, Remarks = remarks, User = user }, transaction, cancellationToken));
        if (lines.Count > 0)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
                InsertLine,
                companyId,
                lines.Select((l, i) => new
                {
                    Id = id,
                    Seq = i + 1,
                    l.Source.ItemId,
                    l.Source.M2Qty,
                    l.Source.M1Qty,
                    l.Source.M0Qty,
                    l.Source.OpenSoQty,
                    l.Source.OpenPoQty,
                    RopQty = l.Source.OffsetRopQty,
                    l.Source.OnhandQty,
                    l.Source.EstimatedPoQty,
                    l.OrderQty,
                    User = user,
                }),
                transaction,
                cancellationToken));
        }
        return id;
    }

    public async Task<bool> UpdateAsync(
        long id, string? remarks, IReadOnlyList<UpdatePurchaseSimulationLineRequest> lines, DateTimeOffset updatedAt, string user,
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                UpdateHeader, companyId, new { Id = id, Remarks = remarks, UpdatedAt = updatedAt, User = user }, transaction, cancellationToken)) == 0)
        {
            return false;
        }
        await connection.ExecuteAsync(CompanySql.Command(
            DeleteMissingLines, companyId, new { Id = id, KeepIds = lines.Select(l => l.Id).ToArray() }, transaction, cancellationToken));
        if (lines.Count > 0)
        {
            await connection.ExecuteAsync(CompanySql.CommandPerRow(
                UpdateLine, companyId, lines.Select(l => new { Id = id, LineId = l.Id, l.OrderQty, User = user }), transaction, cancellationToken));
        }
        return true;
    }

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        await connection.ExecuteAsync(CompanySql.Command(DeleteLines, companyId, new { Id = id }, transaction, cancellationToken));
        return await connection.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;
    }

    // Npgsql reads timestamptz as a UTC DateTime
    private sealed record Row(
        long Id, string PsNo, DateOnly PsDt, string? Remarks, int LineCount, DateTime UpdatedAt, DateTime? CreatedAt, string? CreatedBy,
        string? UpdatedBy)
    {
        public PurchaseSimulationRow ToPurchaseSimulationRow() => new(
            Id, PsNo, PsDt, Remarks, LineCount, Utc(UpdatedAt), CreatedAt is { } created ? Utc(created) : null, CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
