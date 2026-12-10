using System.Data;
using Dapper;
using QuroErp.Application.Sd.ArReceipts;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Domain.Sd.ArReceipts;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Sd.ArReceipts;

/// <summary>
/// AR receipts of the signed-in company (SD-UC-029). Customers and sales invoices are looked up in the company, so another
/// company's id is not found.
/// </summary>
internal sealed class ArReceiptRepository : IArReceiptRepository
{
    private const string Search = """
        SELECT r.id, r.cls_ar_no, r.cls_dt, r.customer_id, c.c_name AS customer_name, r.pay_method, r.currency_code, r.receive_amt,
               r.total_amt
        FROM sd_ar_receipt r LEFT JOIN bc_customer c ON c.id = r.customer_id
        WHERE r.company_id = @CompanyId
          AND (@ClsArNo::varchar IS NULL OR starts_with(r.cls_ar_no, @ClsArNo))
          AND (@CustomerId::bigint IS NULL OR r.customer_id = @CustomerId)
          AND (@FromDt::date IS NULL OR r.cls_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR r.cls_dt <= @ToDt)
        ORDER BY r.cls_dt DESC, r.cls_ar_no DESC
        LIMIT @Limit
        """;

    private const string Find = """
        SELECT r.id, r.cls_ar_no, r.customer_id, c.c_name AS customer_name, r.cls_dt, r.pay_method, r.currency_code, r.exchange_rate,
               r.ref_no, r.receive_amt, r.total_amt, r.dc_amt, r.remarks, r.updated_at, r.created_at, r.created_by, r.updated_by
        FROM sd_ar_receipt r LEFT JOIN bc_customer c ON c.id = r.customer_id
        WHERE r.company_id = @CompanyId AND r.id = @Id
        """;

    private const string Lock = "SELECT id FROM sd_ar_receipt WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    // The Credit column: every Credit Memo applied to the invoice, by any path (SD-BR-260); read only here
    private const string CreditOf = """
        coalesce((SELECT sum(cc.cls_amt) FROM sd_cm_clear cc JOIN sd_cm_apply a ON a.id = cc.cm_apply_id
                  WHERE a.company_id = @CompanyId AND a.sales_invoice_id = s.id), 0)
        """;

    private const string SelectLines = """
        SELECT x.id, x.seq, x.sales_invoice_id, s.dn_no, s.dn_dt, s.due_dt, coalesce(s.tot_dn_amt, 0) AS tot_dn_amt,
               coalesce(s.bal_amt, 0) AS bal_amt, x.cls_amt,
        """ + CreditOf + """
         AS credit_amt, x.dc_amt, x.fx_diff_base_amt
        FROM sd_ar_clear x
        JOIN sd_sales_invoice s ON s.id = x.sales_invoice_id
        WHERE x.company_id = @CompanyId AND x.ar_receipt_id = @Id
        ORDER BY x.seq
        """;

    private const string SelectCustomer = "SELECT id, c_name, currency_code FROM bc_customer WHERE company_id = @CompanyId AND id = @Id";

    // In id order, so two receipts of the same invoices cannot deadlock; FOR UPDATE reads each row as it is after the lock
    private const string LockInvoices = """
        SELECT id, dn_no, coalesce(type, '') AS type, status, coalesce(customer_id, 0) AS customer_id, currency_code, exchange_rate,
               coalesce(tot_dn_amt, 0) AS tot_dn_amt, coalesce(bal_amt, 0) AS bal_amt
        FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND id = ANY(@Ids)
        ORDER BY id
        FOR UPDATE
        """;

    private const string InsertHeader = """
        INSERT INTO sd_ar_receipt (company_id, cls_ar_no, customer_id, pay_method, cls_dt, ref_no, remarks, total_amt, dc_amt, receive_amt,
                                   currency_code, exchange_rate, business_place_id, created_by, updated_by)
        VALUES (@CompanyId, @ClsArNo, @CustomerId, @PayMethod, @ClsDt, @RefNo, @Remarks, @TotalAmt, @DcAmt, @ReceiveAmt, @CurrencyCode,
                @ExchangeRate, @BusinessPlaceId, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE sd_ar_receipt
        SET pay_method = @PayMethod, cls_dt = @ClsDt, ref_no = @RefNo, remarks = @Remarks, total_amt = @TotalAmt, dc_amt = @DcAmt,
            receive_amt = @ReceiveAmt, currency_code = @CurrencyCode, exchange_rate = @ExchangeRate, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteLines = "DELETE FROM sd_ar_clear WHERE company_id = @CompanyId AND ar_receipt_id = @Id AND id = ANY(@Ids)";

    private const string UpdateLine = """
        UPDATE sd_ar_clear
        SET cls_dt = @ClsDt, fx_diff_base_amt = @FxDiffBaseAmt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND ar_receipt_id = @Id AND id = @LineId
          AND (cls_dt IS DISTINCT FROM @ClsDt OR fx_diff_base_amt IS DISTINCT FROM @FxDiffBaseAmt)
        """;

    private const string InsertLine = """
        INSERT INTO sd_ar_clear (company_id, ar_receipt_id, seq, sales_invoice_id, cls_dt, cls_amt, dc_amt, fx_diff_base_amt, created_by,
                                 updated_by)
        VALUES (@CompanyId, @Id, @Seq, @SalesInvoiceId, @ClsDt, @ClsAmt, @DcAmt, @FxDiffBaseAmt, @User, @User)
        """;

    private const string UpdateInvoice = """
        UPDATE sd_sales_invoice
        SET bal_amt = @BalAmt, status = @Status, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @SalesInvoiceId
        """;

    private const string DeleteAllLines = "DELETE FROM sd_ar_clear WHERE company_id = @CompanyId AND ar_receipt_id = @Id";

    private const string Delete = "DELETE FROM sd_ar_receipt WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    private const string SelectOpenInvoices = """
        SELECT s.id AS sales_invoice_id, s.dn_no, s.dn_dt, s.due_dt, s.currency_code, s.exchange_rate, coalesce(s.tot_dn_amt, 0) AS tot_dn_amt,
               coalesce(s.bal_amt, 0) AS bal_amt,
        """ + CreditOf + """
         AS credit_amt
        FROM sd_sales_invoice s
        WHERE s.company_id = @CompanyId AND s.customer_id = @CustomerId AND s.type = 'IV' AND coalesce(s.status, '') <> 'VO'
          AND s.bal_amt > 0
          AND (@CurrencyCode::varchar IS NULL OR s.currency_code = @CurrencyCode)
          AND (@ExcludeReceiptId::bigint IS NULL OR NOT EXISTS (
                SELECT 1 FROM sd_ar_clear x
                WHERE x.company_id = @CompanyId AND x.ar_receipt_id = @ExcludeReceiptId AND x.sales_invoice_id = s.id))
        ORDER BY s.dn_dt, s.dn_no
        """;

    public async Task<IReadOnlyList<ArReceiptSummaryDto>> SearchAsync(
        ArReceiptSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ArReceiptSummaryDto>(CompanySql.Command(
            Search,
            companyId,
            new { ClsArNo = Upper(query.ClsArNo), query.CustomerId, query.FromDt, query.ToDt, Limit = limit },
            transaction,
            cancellationToken))];

    public async Task<ArReceiptRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToArReceiptRow();
    }

    public async Task<IReadOnlyList<ArClearRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ArClearRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public Task<ArReceiptCustomerRow?> FindCustomerAsync(
        long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ArReceiptCustomerRow>(
            CompanySql.Command(SelectCustomer, companyId, new { Id = customerId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<ReceiptInvoice>> LockInvoicesAsync(
        IReadOnlyCollection<long> invoiceIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        invoiceIds.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<ReceiptInvoice>(
                CompanySql.Command(LockInvoices, companyId, new { Ids = invoiceIds.ToArray() }, transaction, cancellationToken))];

    public Task<long> InsertAsync(
        string clsArNo, long businessPlaceId, ArReceiptWrite receipt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId, HeaderParameters(receipt, user, new { ClsArNo = clsArNo, BusinessPlaceId = businessPlaceId }),
            transaction, cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, ArReceiptWrite receipt, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateHeader, companyId, HeaderParameters(receipt, user, new { Id = id, UpdatedAt = updatedAt }), transaction,
            cancellationToken)) == 1;

    public async Task WriteLinesAsync(
        long id, DateOnly clsDt, IReadOnlyList<ArClear> lines, IReadOnlyCollection<long> deletedLineIds, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (deletedLineIds.Count > 0)
        {
            await connection.ExecuteAsync(CompanySql.Command(
                DeleteLines, companyId, new { Id = id, Ids = deletedLineIds.ToArray() }, transaction, cancellationToken));
        }
        await connection.ExecuteAsync(CompanySql.CommandPerRow(
            UpdateLine,
            companyId,
            lines.Where(l => l.Id is not null).Select(l => new { Id = id, LineId = l.Id, ClsDt = clsDt, l.FxDiffBaseAmt, User = user }),
            transaction,
            cancellationToken));
        await connection.ExecuteAsync(CompanySql.CommandPerRow(
            InsertLine,
            companyId,
            lines.Where(l => l.Id is null)
                .Select(l => new { Id = id, l.Seq, l.SalesInvoiceId, ClsDt = clsDt, l.ClsAmt, l.DcAmt, l.FxDiffBaseAmt, User = user }),
            transaction,
            cancellationToken));
    }

    public Task UpdateInvoicesAsync(
        IReadOnlyList<InvoiceReceipt> invoices, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            UpdateInvoice,
            companyId,
            invoices.Select(i => new { i.SalesInvoiceId, i.BalAmt, i.Status, User = user }),
            transaction,
            cancellationToken));

    public async Task<bool> DeleteAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(DeleteAllLines, companyId, new { Id = id }, transaction, cancellationToken));
        return await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;
    }

    public async Task<IReadOnlyList<OpenSalesInvoiceDto>> FindOpenInvoicesAsync(
        long customerId, string? currencyCode, long? excludeReceiptId, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenSalesInvoiceDto>(CompanySql.Command(
            SelectOpenInvoices,
            companyId,
            new { CustomerId = customerId, CurrencyCode = currencyCode, ExcludeReceiptId = excludeReceiptId },
            transaction,
            cancellationToken))];

    private static DynamicParameters HeaderParameters(ArReceiptWrite receipt, string user, object keys)
    {
        var h = receipt.Header;
        var parameters = new DynamicParameters(new
        {
            h.CustomerId,
            h.PayMethod,
            h.ClsDt,
            h.RefNo,
            h.Remarks,
            receipt.TotalAmt,
            receipt.DcAmt,
            h.ReceiveAmt,
            h.CurrencyCode,
            h.ExchangeRate,
            User = user,
        });
        parameters.AddDynamicParams(keys);
        return parameters;
    }

    private static string? Upper(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id, string ClsArNo, long? CustomerId, string? CustomerName, DateOnly ClsDt, string PayMethod, string CurrencyCode,
        decimal ExchangeRate, string? RefNo, decimal ReceiveAmt, decimal TotalAmt, decimal DcAmt, string? Remarks, DateTime UpdatedAt,
        DateTime? CreatedAt, string? CreatedBy, string? UpdatedBy)
    {
        public ArReceiptRow ToArReceiptRow() => new(
            Id, ClsArNo, CustomerId, CustomerName, ClsDt, PayMethod, CurrencyCode, ExchangeRate, RefNo, ReceiveAmt, TotalAmt, DcAmt, Remarks,
            Utc(UpdatedAt), CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
