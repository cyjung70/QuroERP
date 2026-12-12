using System.Data;
using Dapper;
using QuroErp.Application.Sd.CreditMemos;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Infrastructure.Common.Persistence;
using QuroErp.Infrastructure.Mm.Inventory;

namespace QuroErp.Infrastructure.Sd.CreditMemos;

/// <summary>
/// Credit Memos (sd_sales_invoice type CM) of the signed-in company. Every query reads type CM only, so an invoice id is not found
/// (SD-BR-120). Lines take Location and Lot '*': a Credit Memo moves no stock (SD-BR-205).
/// </summary>
internal sealed class CreditMemoRepository : ICreditMemoRepository
{
    // MadeByDocument: a line cancels an invoice line (SD-BR-145), or a sales return made it (SD-BR-557); OriginalDnNo is the cancelled
    // invoice. Restocked: a migrated line took stock back (SD-BR-214)
    private const string HeaderColumns = """
        d.id, d.dn_no, d.status, coalesce(d.customer_id, 0) AS customer_id, c.c_name AS customer_name, c.addr1, c.addr2, c.city, c.state,
        c.country, c.zip_code, coalesce(d.dn_dt, d.created_at::date) AS dn_dt, d.warehouse_id, d.business_place_id, d.currency_code,
        d.exchange_rate, d.rep, d.remarks, coalesce(d.cm_reason01, false) AS r1, coalesce(d.cm_reason02, false) AS r2,
        coalesce(d.cm_reason03, false) AS r3, coalesce(d.cm_reason04, false) AS r4, coalesce(d.cm_reason05, false) AS r5,
        coalesce(d.cm_reason06, false) AS r6, coalesce(d.cm_reason07, false) AS r7, coalesce(d.cm_reason08, false) AS r8, d.supply_amt,
        d.tax_amt, coalesce(d.tot_dn_amt, 0) AS tot_dn_amt, d.tot_base_amt, coalesce(d.bal_amt, 0) AS bal_amt,
        (o.dn_no IS NOT NULL OR d.sales_return_id IS NOT NULL) AS made_by_document,
        o.dn_no AS original_dn_no, d.updated_at, d.created_at, d.created_by, d.updated_by,
        EXISTS (SELECT 1 FROM sd_sales_invoice_line r WHERE r.company_id = d.company_id AND r.sales_invoice_id = d.id AND r.restock) AS restocked,
        d.sales_return_id, d.tax_included
        """;

    private const string HeaderFrom = """
        FROM sd_sales_invoice d
        LEFT JOIN bc_customer c ON c.id = d.customer_id
        LEFT JOIN LATERAL (SELECT i.dn_no FROM sd_sales_invoice_line x
                           JOIN sd_sales_invoice_line l ON l.id = x.cancelled_invoice_line_id
                           JOIN sd_sales_invoice i ON i.id = l.sales_invoice_id
                           WHERE x.company_id = d.company_id AND x.sales_invoice_id = d.id
                           ORDER BY x.seq LIMIT 1) o ON true
        """;

    private const string Search = $"""
        SELECT {HeaderColumns}
        {HeaderFrom}
        WHERE d.company_id = @CompanyId AND d.type = 'CM'
          AND (@DnNo::varchar IS NULL OR starts_with(d.dn_no, @DnNo))
          AND (@CustomerId::bigint IS NULL OR d.customer_id = @CustomerId)
          AND (@CustomerNamePattern::varchar IS NULL OR c.c_name ILIKE @CustomerNamePattern ESCAPE '\')
          AND (@FromDt::date IS NULL OR d.dn_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR d.dn_dt <= @ToDt)
        ORDER BY d.dn_dt DESC NULLS LAST, d.dn_no DESC
        LIMIT @Limit
        """;

    private const string Find = $"""
        SELECT {HeaderColumns}
        {HeaderFrom}
        WHERE d.company_id = @CompanyId AND d.id = @Id AND d.type = 'CM'
        """;

    private const string Lock = "SELECT id FROM sd_sales_invoice WHERE company_id = @CompanyId AND id = @Id AND type = 'CM' FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, coalesce(l.item_id, 0) AS item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit,
               coalesce(l.dn_qty, 0) AS dn_qty, coalesce(l.dn_prc, 0) AS dn_prc, coalesce(l.dn_amt, 0) AS dn_amt, i.so_usd_prc AS std_prc,
               l.tax_code_id, l.supply_amt, l.tax_amt
        FROM sd_sales_invoice_line l
        LEFT JOIN bc_item i ON i.id = l.item_id
        WHERE l.company_id = @CompanyId AND l.sales_invoice_id = @Id
        ORDER BY l.seq
        """;

    private const string InsertHeader = """
        INSERT INTO sd_sales_invoice (company_id, dn_no, customer_id, dn_dt, ship_dt, due_dt, tot_dn_amt, bal_amt, remarks, type, status, rep,
                                      currency_code, exchange_rate, supply_amt, tax_amt, tot_base_amt, warehouse_id, business_place_id, cm_reason01,
                                      cm_reason02, cm_reason03, cm_reason04, cm_reason05, cm_reason06, cm_reason07, cm_reason08, tax_included,
                                      created_by, updated_by)
        VALUES (@CompanyId, @DnNo, @CustomerId, @DnDt, @DnDt, @DnDt, @TotDnAmt, @TotDnAmt, @Remarks, 'CM', 'OP', @Rep, @CurrencyCode,
                @ExchangeRate, @SupplyAmt, @TaxAmt, @TotBaseAmt, @WarehouseId, @BusinessPlaceId, @R1, @R2, @R3, @R4, @R5, @R6, @R7, @R8,
                @TaxIncluded, @User, @User)
        RETURNING id
        """;

    // SD-BR-209: balance = total, as nothing is applied yet (the service checks it before the update)
    private const string UpdateHeader = """
        UPDATE sd_sales_invoice
        SET dn_dt = @DnDt, ship_dt = @DnDt, due_dt = @DnDt, tot_dn_amt = @TotDnAmt, bal_amt = @TotDnAmt, remarks = @Remarks, status = 'OP',
            rep = @Rep, supply_amt = @SupplyAmt, tax_amt = @TaxAmt, tot_base_amt = @TotBaseAmt, cm_reason01 = @R1, cm_reason02 = @R2,
            cm_reason03 = @R3, cm_reason04 = @R4, cm_reason05 = @R5, cm_reason06 = @R6, cm_reason07 = @R7, cm_reason08 = @R8,
            tax_included = @TaxIncluded, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND type = 'CM' AND updated_at = @UpdatedAt
        """;

    private const string InsertLine = $"""
        {StockKeys.EnsureStarRows}
        INSERT INTO sd_sales_invoice_line (company_id, sales_invoice_id, seq, item_id, item_name, dn_qty, dn_prc, dn_amt, warehouse_id,
                                           location_id, tax_code_id, supply_amt, tax_amt, lot_id, restock, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @ItemName, @DnQty, @DnPrc, @DnAmt, @WarehouseId, {StockKeys.StarLocationId}, @TaxCodeId,
                @SupplyAmt, @TaxAmt, {StockKeys.StarLotId}, false, @User, @User)
        """;

    private const string UpdateLine = """
        UPDATE sd_sales_invoice_line
        SET item_name = @ItemName, dn_qty = @DnQty, dn_prc = @DnPrc, dn_amt = @DnAmt, tax_code_id = @TaxCodeId,
            supply_amt = @SupplyAmt, tax_amt = @TaxAmt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND sales_invoice_id = @Id AND id = @LineId
        """;

    private const string DeleteLines =
        "DELETE FROM sd_sales_invoice_line WHERE company_id = @CompanyId AND sales_invoice_id = @Id AND id = ANY(@Ids)";

    // The lines go with the header (ON DELETE CASCADE)
    private const string DeleteHeader =
        "DELETE FROM sd_sales_invoice WHERE company_id = @CompanyId AND id = @Id AND type = 'CM' AND updated_at = @UpdatedAt";

    private const string SelectTaxLines = """
        SELECT l.seq, t.tax_kind
        FROM sd_sales_invoice_line l JOIN bc_tax_code t ON t.id = l.tax_code_id
        WHERE l.company_id = @CompanyId AND l.sales_invoice_id = @Id
        ORDER BY l.seq
        """;

    public async Task<IReadOnlyList<CreditMemoRow>> SearchAsync(
        CreditMemoSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<Row>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                DnNo = string.IsNullOrWhiteSpace(query.DnNo) ? null : query.DnNo.Trim().ToUpperInvariant(),
                query.CustomerId,
                CustomerNamePattern = string.IsNullOrWhiteSpace(query.CustomerName) ? null : "%" + EscapeLike(query.CustomerName.Trim()) + "%",
                query.FromDt,
                query.ToDt,
                Limit = limit,
            },
            transaction,
            cancellationToken))).Select(r => r.ToCreditMemoRow())];

    public async Task<CreditMemoRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToCreditMemoRow();
    }

    public async Task<IReadOnlyList<CreditMemoLineRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CreditMemoLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))).AsList();

    public async Task<long> InsertAsync(
        string dnNo, long businessPlaceId, CreditMemoSave header, IReadOnlyList<CreditMemoLineSave> lines, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId, HeaderParameters(header, user, new { DnNo = dnNo, BusinessPlaceId = businessPlaceId }),
            transaction, cancellationToken));
        await WriteLinesAsync(id, header.WarehouseId, lines, user, companyId, transaction, cancellationToken);
        return id;
    }

    public async Task<bool> UpdateAsync(
        long id, CreditMemoSave header, IReadOnlyCollection<long> deletedLineIds, IReadOnlyList<CreditMemoLineSave> lines,
        DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                UpdateHeader, companyId, HeaderParameters(header, user, new { Id = id, UpdatedAt = updatedAt }), transaction, cancellationToken)) == 0)
        {
            return false;
        }
        if (deletedLineIds.Count > 0)
        {
            await connection.ExecuteAsync(CompanySql.Command(
                DeleteLines, companyId, new { Id = id, Ids = deletedLineIds.ToArray() }, transaction, cancellationToken));
        }
        await WriteLinesAsync(id, header.WarehouseId, lines, user, companyId, transaction, cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            DeleteHeader, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) > 0;

    public async Task<IReadOnlyList<CreditMemoTaxLine>> FindTaxLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<CreditMemoTaxLine>(
            CompanySql.Command(SelectTaxLines, companyId, new { Id = id }, transaction, cancellationToken))).AsList();

    // Saved lines (Id) are changed in place and keep their seq, item and '*' keys; new lines are added (SD-BR-211)
    private static async Task WriteLinesAsync(
        long id, long warehouseId, IReadOnlyList<CreditMemoLineSave> lines, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var l in lines)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                l.Id is null ? InsertLine : UpdateLine,
                companyId,
                new
                {
                    Id = id,
                    LineId = l.Id,
                    l.Seq,
                    l.ItemId,
                    l.ItemName,
                    l.DnQty,
                    l.DnPrc,
                    l.DnAmt,
                    WarehouseId = warehouseId,
                    l.TaxCodeId,
                    l.SupplyAmt,
                    l.TaxAmt,
                    User = user,
                },
                transaction,
                cancellationToken));
        }
    }

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DynamicParameters HeaderParameters(CreditMemoSave h, string user, object keys)
    {
        var r = h.Reasons;
        var parameters = new DynamicParameters(new
        {
            h.CustomerId,
            h.DnDt,
            h.CurrencyCode,
            h.ExchangeRate,
            h.WarehouseId,
            h.Rep,
            h.Remarks,
            h.SupplyAmt,
            h.TaxAmt,
            h.TotDnAmt,
            h.TotBaseAmt,
            h.TaxIncluded,
            R1 = r[0],
            R2 = r[1],
            R3 = r[2],
            R4 = r[3],
            R5 = r[4],
            R6 = r[5],
            R7 = r[6],
            R8 = r[7],
            User = user,
        });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string DnNo, string? Status, long CustomerId, string? CustomerName, string? Addr1, string? Addr2, string? City, string? State,
        string? Country, string? ZipCode, DateOnly DnDt, long WarehouseId, long? BusinessPlaceId, string CurrencyCode, decimal ExchangeRate,
        string? Rep, string? Remarks, bool R1, bool R2, bool R3, bool R4, bool R5, bool R6, bool R7, bool R8, decimal SupplyAmt, decimal TaxAmt,
        decimal TotDnAmt, decimal TotBaseAmt, decimal BalAmt, bool MadeByDocument, string? OriginalDnNo, DateTime UpdatedAt, DateTime? CreatedAt,
        string? CreatedBy, string? UpdatedBy, bool Restocked, long? SalesReturnId, bool TaxIncluded)
    {
        public CreditMemoRow ToCreditMemoRow() => new(
            Id, DnNo, Status, CustomerId, CustomerName, Addr1, Addr2, City, State, Country, ZipCode, DnDt, WarehouseId, BusinessPlaceId,
            CurrencyCode, ExchangeRate, Rep, Remarks, [R1, R2, R3, R4, R5, R6, R7, R8], SupplyAmt, TaxAmt, TotDnAmt, TotBaseAmt, BalAmt,
            MadeByDocument, OriginalDnNo, Utc(UpdatedAt), CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy, Restocked, SalesReturnId,
            TaxIncluded);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
