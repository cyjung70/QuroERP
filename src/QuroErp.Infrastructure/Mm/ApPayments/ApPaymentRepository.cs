using System.Data;
using Dapper;
using QuroErp.Application.Mm.ApPayments;
using QuroErp.Contracts.Mm.ApPayments;
using QuroErp.Domain.Mm.ApPayments;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.ApPayments;

/// <summary>
/// AP payments of the signed-in company (MM-UC-020). Vendors and supplier invoices are looked up in the company, so another
/// company's id is not found.
/// </summary>
internal sealed class ApPaymentRepository : IApPaymentRepository
{
    private const string Search = """
        SELECT p.id, p.cls_ap_no, p.cls_dt, p.vendor_id, v.v_name AS vendor_name, p.pay_method, p.currency_code, p.pay_amt, p.total_amt
        FROM mm_ap_payment p LEFT JOIN bc_vendor v ON v.id = p.vendor_id
        WHERE p.company_id = @CompanyId
          AND (@ClsApNo::varchar IS NULL OR starts_with(p.cls_ap_no, @ClsApNo))
          AND (@VendorId::bigint IS NULL OR p.vendor_id = @VendorId)
          AND (@FromDt::date IS NULL OR p.cls_dt >= @FromDt)
          AND (@ToDt::date IS NULL OR p.cls_dt <= @ToDt)
        ORDER BY p.cls_dt DESC, p.cls_ap_no DESC
        LIMIT @Limit
        """;

    private const string Find = """
        SELECT p.id, p.cls_ap_no, p.vendor_id, v.v_name AS vendor_name, p.cls_dt, p.pay_method, p.currency_code, p.exchange_rate, p.ref_no,
               p.pay_amt, p.total_amt, p.remarks, p.updated_at, p.created_at, p.created_by, p.updated_by
        FROM mm_ap_payment p LEFT JOIN bc_vendor v ON v.id = p.vendor_id
        WHERE p.company_id = @CompanyId AND p.id = @Id
        """;

    private const string Lock = "SELECT id FROM mm_ap_payment WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectLines = """
        SELECT c.id, c.seq, c.supplier_invoice_id, s.invoice_no, s.type, s.invoice_dt, s.due_dt, s.ref_no, s.tot_amt, s.bal_amt, c.cls_amt,
               c.fx_diff_base_amt
        FROM mm_ap_clear c
        JOIN mm_supplier_invoice s ON s.id = c.supplier_invoice_id
        WHERE c.company_id = @CompanyId AND c.ap_payment_id = @Id
        ORDER BY c.seq
        """;

    private const string SelectVendor = "SELECT id, v_name, currency_code FROM bc_vendor WHERE company_id = @CompanyId AND id = @Id";

    // In id order, so two payments of the same invoices cannot deadlock; FOR UPDATE reads each row as it is after the lock
    private const string LockInvoices = """
        SELECT id, invoice_no, type, status, vendor_id, currency_code, exchange_rate, tot_amt, cls_amt, bal_amt, confirm_status
        FROM mm_supplier_invoice
        WHERE company_id = @CompanyId AND id = ANY(@Ids)
        ORDER BY id
        FOR UPDATE
        """;

    private const string InsertHeader = """
        INSERT INTO mm_ap_payment (company_id, cls_ap_no, vendor_id, pay_method, cls_dt, ref_no, remarks, total_amt, pay_amt, currency_code,
                                   exchange_rate, business_place_id, created_by, updated_by)
        VALUES (@CompanyId, @ClsApNo, @VendorId, @PayMethod, @ClsDt, @RefNo, @Remarks, @TotalAmt, @PayAmt, @CurrencyCode, @ExchangeRate,
                @BusinessPlaceId, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE mm_ap_payment
        SET pay_method = @PayMethod, cls_dt = @ClsDt, ref_no = @RefNo, remarks = @Remarks, total_amt = @TotalAmt, pay_amt = @PayAmt,
            currency_code = @CurrencyCode, exchange_rate = @ExchangeRate, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt
        """;

    private const string DeleteLines = "DELETE FROM mm_ap_clear WHERE company_id = @CompanyId AND ap_payment_id = @Id AND id = ANY(@Ids)";

    private const string UpdateLine = """
        UPDATE mm_ap_clear
        SET cls_dt = @ClsDt, fx_diff_base_amt = @FxDiffBaseAmt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND ap_payment_id = @Id AND id = @LineId
          AND (cls_dt IS DISTINCT FROM @ClsDt OR fx_diff_base_amt IS DISTINCT FROM @FxDiffBaseAmt)
        """;

    private const string InsertLine = """
        INSERT INTO mm_ap_clear (company_id, ap_payment_id, seq, supplier_invoice_id, cls_dt, cls_amt, fx_diff_base_amt, created_by, updated_by)
        VALUES (@CompanyId, @Id, @Seq, @SupplierInvoiceId, @ClsDt, @ClsAmt, @FxDiffBaseAmt, @User, @User)
        """;

    private const string UpdateInvoice = """
        UPDATE mm_supplier_invoice
        SET cls_amt = @ClsAmt, bal_amt = @BalAmt, status = @Status, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @SupplierInvoiceId
        """;

    private const string DeleteAllLines = "DELETE FROM mm_ap_clear WHERE company_id = @CompanyId AND ap_payment_id = @Id";

    private const string Delete = "DELETE FROM mm_ap_payment WHERE company_id = @CompanyId AND id = @Id AND updated_at = @UpdatedAt";

    private const string SelectOpenInvoices = """
        SELECT s.id AS supplier_invoice_id, s.invoice_no, s.type, s.invoice_dt, s.due_dt, s.ref_no, s.currency_code, s.exchange_rate,
               s.tot_amt, s.bal_amt
        FROM mm_supplier_invoice s
        WHERE s.company_id = @CompanyId AND s.vendor_id = @VendorId AND s.status <> 'VO' AND s.bal_amt <> 0 AND s.confirm_status = 'CF'
          AND (@CurrencyCode::varchar IS NULL OR s.currency_code = @CurrencyCode)
          AND (@ExcludePaymentId::bigint IS NULL OR NOT EXISTS (
                SELECT 1 FROM mm_ap_clear x
                WHERE x.company_id = @CompanyId AND x.ap_payment_id = @ExcludePaymentId AND x.supplier_invoice_id = s.id))
        ORDER BY s.due_dt, s.invoice_no
        """;

    public async Task<IReadOnlyList<ApPaymentSummaryDto>> SearchAsync(
        ApPaymentSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ApPaymentSummaryDto>(CompanySql.Command(
            Search,
            companyId,
            new { ClsApNo = Upper(query.ClsApNo), query.VendorId, query.FromDt, query.ToDt, Limit = limit },
            transaction,
            cancellationToken))];

    public async Task<ApPaymentRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(Lock, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(
            CompanySql.Command(Find, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToApPaymentRow();
    }

    public async Task<IReadOnlyList<ApClearRow>> FindLinesAsync(
        long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<ApClearRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = id }, transaction, cancellationToken))];

    public Task<ApPaymentVendorRow?> FindVendorAsync(long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<ApPaymentVendorRow>(
            CompanySql.Command(SelectVendor, companyId, new { Id = vendorId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<PaymentInvoice>> LockInvoicesAsync(
        IReadOnlyCollection<long> invoiceIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        invoiceIds.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<PaymentInvoice>(
                CompanySql.Command(LockInvoices, companyId, new { Ids = invoiceIds.ToArray() }, transaction, cancellationToken))];

    public Task<long> InsertAsync(
        string clsApNo, long businessPlaceId, ApPaymentWrite payment, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId, HeaderParameters(payment, user, new { ClsApNo = clsApNo, BusinessPlaceId = businessPlaceId }),
            transaction, cancellationToken));

    public async Task<bool> UpdateAsync(
        long id, ApPaymentWrite payment, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateHeader, companyId, HeaderParameters(payment, user, new { Id = id, UpdatedAt = updatedAt }), transaction,
            cancellationToken)) == 1;

    public async Task WriteLinesAsync(
        long id, DateOnly clsDt, IReadOnlyList<ApClear> lines, IReadOnlyCollection<long> deletedLineIds, string user, long companyId,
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
                .Select(l => new { Id = id, l.Seq, l.SupplierInvoiceId, ClsDt = clsDt, l.ClsAmt, l.FxDiffBaseAmt, User = user }),
            transaction,
            cancellationToken));
    }

    public Task UpdateInvoicesAsync(
        IReadOnlyList<InvoicePayment> invoices, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            UpdateInvoice,
            companyId,
            invoices.Select(i => new { i.SupplierInvoiceId, i.ClsAmt, i.BalAmt, i.Status, User = user }),
            transaction,
            cancellationToken));

    public async Task<bool> DeleteAsync(
        long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(DeleteAllLines, companyId, new { Id = id }, transaction, cancellationToken));
        return await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete, companyId, new { Id = id, UpdatedAt = updatedAt }, transaction, cancellationToken)) == 1;
    }

    public async Task<IReadOnlyList<OpenSupplierInvoiceDto>> FindOpenInvoicesAsync(
        long vendorId, string? currencyCode, long? excludePaymentId, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<OpenSupplierInvoiceDto>(CompanySql.Command(
            SelectOpenInvoices,
            companyId,
            new { VendorId = vendorId, CurrencyCode = currencyCode, ExcludePaymentId = excludePaymentId },
            transaction,
            cancellationToken))];

    private static DynamicParameters HeaderParameters(ApPaymentWrite payment, string user, object keys)
    {
        var h = payment.Header;
        var parameters = new DynamicParameters(new
        {
            h.VendorId,
            h.PayMethod,
            h.ClsDt,
            h.RefNo,
            h.Remarks,
            payment.TotalAmt,
            h.PayAmt,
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
        long Id, string ClsApNo, long? VendorId, string? VendorName, DateOnly ClsDt, string PayMethod, string CurrencyCode,
        decimal ExchangeRate, string? RefNo, decimal PayAmt, decimal TotalAmt, string? Remarks, DateTime UpdatedAt, DateTime? CreatedAt,
        string? CreatedBy, string? UpdatedBy)
    {
        public ApPaymentRow ToApPaymentRow() => new(
            Id, ClsApNo, VendorId, VendorName, ClsDt, PayMethod, CurrencyCode, ExchangeRate, RefNo, PayAmt, TotalAmt, Remarks, Utc(UpdatedAt),
            CreatedAt is { } c ? Utc(c) : null, CreatedBy, UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
