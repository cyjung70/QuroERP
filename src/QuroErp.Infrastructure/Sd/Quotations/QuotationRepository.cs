using System.Data;
using Dapper;
using QuroErp.Application.Sd.Quotations;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Domain.Sd.Quotations;
using QuroErp.Domain.Sd.SalesOrders;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Sd.Quotations;

/// <summary>
/// Quotations of the signed-in company (SD-UC-053). Customers, items and tax codes are looked up in the company, so another company's
/// id is not found.
/// </summary>
internal sealed class QuotationRepository : IQuotationRepository
{
    // all_converted: lines exist and none has quantity left (SD-BR-654)
    private const string HeaderColumns = """
        q.id, q.quotation_no, q.status, q.customer_id, c.c_name AS customer_name, q.quotation_dt, q.valid_to, q.currency_code,
        q.exchange_rate, q.tax_included, q.lost_reason, q.ship_name, q.ship_addr1, q.ship_addr2, q.ship_city, q.ship_state,
        q.ship_zip_code, q.ship_country, q.ship_phone, q.remarks, c.dc_status, q.supply_amt, q.tax_amt, q.tot_amt, q.tot_base_amt,
        (EXISTS (SELECT 1 FROM sd_quotation_line l WHERE l.company_id = q.company_id AND l.quotation_id = q.id)
         AND NOT EXISTS (SELECT 1 FROM sd_quotation_line l
                         WHERE l.company_id = q.company_id AND l.quotation_id = q.id AND l.converted_qty < l.qty)) AS all_converted,
        q.updated_at, q.created_at, q.created_by, q.updated_by
        """;

    // The status condition is the visible status (SD-BR-654), as QuotationRules.VisibleStatus computes it
    private const string Search = $"""
        SELECT * FROM (
            SELECT {HeaderColumns}
            FROM sd_quotation q LEFT JOIN bc_customer c ON c.id = q.customer_id
            WHERE q.company_id = @CompanyId
              AND (@QuotationNo::varchar IS NULL OR starts_with(q.quotation_no, @QuotationNo))
              AND (@CustomerId::bigint IS NULL OR q.customer_id = @CustomerId)
              AND (@FromDt::date IS NULL OR q.quotation_dt >= @FromDt)
              AND (@ToDt::date IS NULL OR q.quotation_dt <= @ToDt)
        ) s
        WHERE @Status::varchar IS NULL
           OR (CASE WHEN s.all_converted THEN 'CV' WHEN s.status = 'OP' AND s.valid_to < @Today THEN 'EX' ELSE s.status END) = @Status
        ORDER BY s.quotation_dt DESC, s.quotation_no DESC
        LIMIT @Limit
        """;

    private const string Find = $"""
        SELECT {HeaderColumns}
        FROM sd_quotation q LEFT JOIN bc_customer c ON c.id = q.customer_id
        WHERE q.company_id = @CompanyId AND q.id = @Id
        """;

    private const string Lock = "SELECT id FROM sd_quotation WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT l.id, l.seq, l.item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.unit, l.qty, l.prc, l.amt, l.dc_cd,
               l.dc_rate, i.so_usd_prc AS std_prc, l.tax_code_id, l.supply_amt, l.tax_amt, l.converted_qty
        FROM sd_quotation_line l LEFT JOIN bc_item i ON i.id = l.item_id
        WHERE l.company_id = @CompanyId AND l.quotation_id = @Id
        ORDER BY l.seq
        """;

    private const string LockLines = "SELECT id FROM sd_quotation_line WHERE company_id = @CompanyId AND quotation_id = @Id ORDER BY id FOR UPDATE";

    private const string InsertHeader = """
        INSERT INTO sd_quotation (company_id, quotation_no, customer_id, business_place_id, quotation_dt, valid_to, status, currency_code,
                                  exchange_rate, supply_amt, tax_amt, tot_amt, tot_base_amt, ship_name, ship_addr1, ship_addr2, ship_city,
                                  ship_state, ship_zip_code, ship_country, ship_phone, remarks, tax_included, created_by, updated_by)
        VALUES (@CompanyId, @QuotationNo, @CustomerId, @BusinessPlaceId, @QuotationDt, @ValidTo, 'OP', @CurrencyCode, @ExchangeRate,
                @SupplyAmt, @TaxAmt, @TotAmt, @TotBaseAmt, @ShipName, @ShipAddr1, @ShipAddr2, @ShipCity, @ShipState, @ShipZipCode,
                @ShipCountry, @ShipPhone, @Remarks, @TaxIncluded, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE sd_quotation
        SET customer_id = @CustomerId, quotation_dt = @QuotationDt, valid_to = @ValidTo, currency_code = @CurrencyCode,
            exchange_rate = @ExchangeRate, supply_amt = @SupplyAmt, tax_amt = @TaxAmt, tot_amt = @TotAmt, tot_base_amt = @TotBaseAmt,
            ship_name = @ShipName, ship_addr1 = @ShipAddr1, ship_addr2 = @ShipAddr2, ship_city = @ShipCity, ship_state = @ShipState,
            ship_zip_code = @ShipZipCode, ship_country = @ShipCountry, ship_phone = @ShipPhone, remarks = @Remarks, tax_included = @TaxIncluded,
            updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string UpdateStatus = """
        UPDATE sd_quotation SET status = @Status, lost_reason = @LostReason, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteMissingLines =
        "DELETE FROM sd_quotation_line WHERE company_id = @CompanyId AND quotation_id = @Id AND NOT (id = ANY(@KeepIds))";

    // Kept lines are renumbered; moving them out of the way first keeps (quotation_id, seq) unique
    private const string MoveSeqAside = "UPDATE sd_quotation_line SET seq = -seq WHERE company_id = @CompanyId AND quotation_id = @Id";

    private const string UpdateLine = """
        UPDATE sd_quotation_line
        SET seq = @Seq, item_id = @ItemId, item_name = @ItemName, qty = @Qty, prc = @Prc, amt = @Amt, dc_cd = @DcCd, dc_rate = @DcRate,
            tax_code_id = @TaxCodeId, supply_amt = @SupplyAmt, tax_amt = @TaxAmt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @LineId AND quotation_id = @Id
        """;

    private const string InsertLine = """
        INSERT INTO sd_quotation_line (company_id, quotation_id, seq, item_id, item_name, qty, prc, amt, dc_cd, dc_rate, tax_code_id,
                                       supply_amt, tax_amt, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @ItemId, @ItemName, @Qty, @Prc, @Amt, @DcCd, @DcRate, @TaxCodeId, @SupplyAmt, @TaxAmt, @User, @User)
        """;

    // Lines go with the header (ON DELETE CASCADE)
    private const string Delete = "DELETE FROM sd_quotation WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    // Quotations first and then their lines, in id order: the order a quotation save locks them in
    private const string LockSourceQuotations = """
        SELECT q.id FROM sd_quotation q
        WHERE q.company_id = @CompanyId
          AND q.id IN (SELECT l.quotation_id FROM sd_quotation_line l WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids))
        ORDER BY q.id
        FOR UPDATE
        """;

    private const string SelectSourceLines = """
        SELECT l.id, l.quotation_id, q.quotation_no, q.customer_id, q.currency_code, q.status, q.valid_to, l.seq, l.item_id, l.qty, l.prc,
               l.dc_cd, l.dc_rate, l.tax_code_id, l.converted_qty, q.tax_included
        FROM sd_quotation_line l JOIN sd_quotation q ON q.id = l.quotation_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids)
        ORDER BY l.id
        FOR UPDATE OF l
        """;

    private const string SelectOpenLines = """
        SELECT l.id AS quotation_line_id, q.id AS quotation_id, q.quotation_no, q.quotation_dt, q.valid_to, l.seq, l.item_id, i.item_cd,
               coalesce(l.item_name, i.item_name) AS item_name, i.unit, l.qty, l.converted_qty, l.prc, l.dc_cd, l.dc_rate, l.tax_code_id
        FROM sd_quotation q
        JOIN sd_quotation_line l ON l.company_id = q.company_id AND l.quotation_id = q.id
        LEFT JOIN bc_item i ON i.id = l.item_id
        WHERE q.company_id = @CompanyId AND q.customer_id = @CustomerId AND q.currency_code = @CurrencyCode AND q.status = 'OP'
          AND q.valid_to >= @Today AND l.converted_qty < l.qty
        ORDER BY q.quotation_no, l.seq
        """;

    // A draft order takes no quotation qty until it is confirmed (BC-BR-602)
    private const string RecalculateConverted = """
        UPDATE sd_quotation_line q
        SET converted_qty = coalesce((SELECT sum(coalesce(o.so_qty, 0)) FROM sd_sales_order_line o
                                      JOIN sd_sales_order h ON h.id = o.sales_order_id AND h.company_id = o.company_id
                                      WHERE o.company_id = q.company_id AND o.quotation_line_id = q.id AND h.confirm_status = 'CF'), 0)
        WHERE q.company_id = @CompanyId AND q.id = ANY(@Ids)
        """;

    public async Task<IReadOnlyList<QuotationRow>> SearchAsync(
        QuotationSearchQuery query, DateOnly today, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. (await transaction.Connection!.QueryAsync<Row>(CompanySql.Command(
            Search,
            companyId,
            new
            {
                QuotationNo = string.IsNullOrWhiteSpace(query.QuotationNo) ? null : query.QuotationNo.Trim().ToUpperInvariant(),
                query.CustomerId,
                Status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim().ToUpperInvariant(),
                query.FromDt,
                query.ToDt,
                Today = today,
                Limit = limit,
            },
            transaction,
            cancellationToken))).Select(r => r.ToQuotationRow())];

    public async Task<QuotationRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToQuotationRow();
    }

    public async Task<IReadOnlyList<QuotationLineRow>> FindLinesAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(LockLines, companyId, new { Id = id }, transaction, cancellationToken));
        }
        return (await transaction.Connection!.QueryAsync<QuotationLineRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))).AsList();
    }

    public async Task<long> InsertAsync(
        string quotationNo, long businessPlaceId, QuotationWrite quotation, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var id = await transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId, HeaderParameters(quotation, user, new { QuotationNo = quotationNo, BusinessPlaceId = businessPlaceId }),
            transaction, cancellationToken));
        await InsertLinesAsync(id, quotation.Lines, user, companyId, transaction, cancellationToken);
        return id;
    }

    public async Task<bool> UpdateAsync(
        long id, QuotationWrite quotation, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (await connection.ExecuteAsync(CompanySql.Command(
                UpdateHeader, companyId, HeaderParameters(quotation, user, new { Id = id, UpdatedAt = updatedAt }), transaction, cancellationToken)) == 0)
        {
            return false;
        }
        var kept = quotation.Lines.Where(l => l.Id is not null).ToList();
        await connection.ExecuteAsync(CompanySql.Command(
            DeleteMissingLines, companyId, new { Id = id, KeepIds = kept.Select(l => l.Id!.Value).ToArray() }, transaction, cancellationToken));
        await connection.ExecuteAsync(CompanySql.Command(MoveSeqAside, companyId, new { Id = id }, transaction, cancellationToken));
        foreach (var line in kept)
        {
            // A line id of another quotation means the screen is stale
            if (await connection.ExecuteAsync(CompanySql.Command(UpdateLine, companyId, LineParameters(id, line, user), transaction, cancellationToken)) == 0)
            {
                return false;
            }
        }
        await InsertLinesAsync(id, quotation.Lines.Where(l => l.Id is null), user, companyId, transaction, cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;

    public async Task<bool> SetStatusAsync(
        long id, string status, string? lostReason, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateStatus, companyId, new { Id = id, Status = status, LostReason = lostReason, UpdatedAt = updatedAt, User = user },
            transaction, cancellationToken)) == 1;

    public async Task<IReadOnlyList<QuotationSourceLine>> LockSourceLinesAsync(
        IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (lineIds.Count == 0)
        {
            return [];
        }
        var parameters = new { Ids = lineIds.ToArray() };
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(LockSourceQuotations, companyId, parameters, transaction, cancellationToken));
        return (await transaction.Connection!.QueryAsync<QuotationSourceLine>(
            CompanySql.Command(SelectSourceLines, companyId, parameters, transaction, cancellationToken))).AsList();
    }

    public async Task<IReadOnlyList<OpenQuotationLineRow>> FindOpenLinesAsync(
        long customerId, string currencyCode, DateOnly today, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<OpenQuotationLineRow>(CompanySql.Command(
            SelectOpenLines, companyId, new { CustomerId = customerId, CurrencyCode = currencyCode, Today = today }, transaction,
            cancellationToken))).AsList();

    public async Task RecalculateConvertedQtyAsync(
        IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (lineIds.Count == 0)
        {
            return;
        }
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            RecalculateConverted, companyId, new { Ids = lineIds.ToArray() }, transaction, cancellationToken));
    }

    private static async Task InsertLinesAsync(
        long id, IEnumerable<SalesOrderLine> lines, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        foreach (var line in lines)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(
                InsertLine, companyId, LineParameters(id, line, user), transaction, cancellationToken));
        }
    }

    private static DynamicParameters HeaderParameters(QuotationWrite q, string user, object keys)
    {
        var s = q.ShipTo;
        var t = q.Totals;
        var parameters = new DynamicParameters(new
        {
            q.CustomerId,
            q.QuotationDt,
            q.ValidTo,
            q.CurrencyCode,
            q.ExchangeRate,
            q.TaxIncluded,
            t.SupplyAmt,
            t.TaxAmt,
            TotAmt = t.TotSoAmt,
            t.TotBaseAmt,
            s.ShipName,
            s.ShipAddr1,
            s.ShipAddr2,
            s.ShipCity,
            s.ShipState,
            s.ShipZipCode,
            s.ShipCountry,
            s.ShipPhone,
            q.Remarks,
            User = user,
        });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    private static object LineParameters(long id, SalesOrderLine l, string user) => new
    {
        Id = id,
        LineId = l.Id,
        l.Seq,
        l.ItemId,
        l.ItemName,
        Qty = l.SoQty,
        Prc = l.SoPrc,
        Amt = l.SoAmt,
        l.DcCd,
        l.DcRate,
        l.TaxCodeId,
        l.SupplyAmt,
        l.TaxAmt,
        User = user,
    };

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string QuotationNo, string Status, long CustomerId, string? CustomerName, DateOnly QuotationDt, DateOnly ValidTo,
        string CurrencyCode, decimal ExchangeRate, bool TaxIncluded, string? LostReason, string? ShipName, string? ShipAddr1, string? ShipAddr2,
        string? ShipCity, string? ShipState, string? ShipZipCode, string? ShipCountry, string? ShipPhone, string? Remarks, string? DcStatus,
        decimal SupplyAmt, decimal TaxAmt, decimal TotAmt, decimal TotBaseAmt, bool AllConverted, DateTime UpdatedAt, DateTime? CreatedAt,
        string? CreatedBy, string? UpdatedBy)
    {
        public QuotationRow ToQuotationRow() => new(
            Id, QuotationNo, Status, CustomerId, CustomerName, QuotationDt, ValidTo, CurrencyCode, ExchangeRate, TaxIncluded, LostReason,
            new QuotationShipTo(ShipName, ShipAddr1, ShipAddr2, ShipCity, ShipState, ShipZipCode, ShipCountry, ShipPhone), Remarks, DcStatus,
            SupplyAmt, TaxAmt, TotAmt, TotBaseAmt, AllConverted, Utc(UpdatedAt), CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
