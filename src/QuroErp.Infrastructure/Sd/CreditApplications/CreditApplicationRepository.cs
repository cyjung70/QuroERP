using System.Data;
using Dapper;
using QuroErp.Application.Sd.CreditApplications;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Domain.Sd.CreditApplications;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Sd.CreditApplications;

/// <summary>
/// Credit Memo applications of the signed-in company (SD-UC-030). Invoices and Credit Memos are looked up in the company, so
/// another company's id is not found.
/// </summary>
internal sealed class CreditApplicationRepository : ICreditApplicationRepository
{
    private const string LockInvoice = "SELECT id FROM sd_sales_invoice WHERE company_id = @CompanyId AND id = @Id FOR UPDATE";

    private const string SelectInvoice = """
        SELECT s.id, s.dn_no, coalesce(s.type, '') AS type, s.status, coalesce(s.customer_id, 0) AS customer_id, c.c_name AS customer_name,
               s.currency_code, s.exchange_rate, coalesce(s.tot_dn_amt, 0) AS tot_dn_amt, coalesce(s.bal_amt, 0) AS bal_amt,
               coalesce((SELECT sum(a.cls_amt + a.dc_amt) FROM sd_ar_clear a
                         WHERE a.company_id = @CompanyId AND a.sales_invoice_id = s.id), 0) AS paid_amt,
               coalesce((SELECT sum(x.cls_amt) FROM sd_cm_clear x JOIN sd_cm_apply p ON p.id = x.cm_apply_id
                         WHERE p.company_id = @CompanyId AND p.sales_invoice_id = s.id), 0) AS applied_amt,
               s.updated_at
        FROM sd_sales_invoice s LEFT JOIN bc_customer c ON c.id = s.customer_id
        WHERE s.company_id = @CompanyId AND s.id = @Id
        """;

    private const string SelectHeader = """
        SELECT id, total_amt, cls_dt FROM sd_cm_apply
        WHERE company_id = @CompanyId AND sales_invoice_id = @SalesInvoiceId AND apply_flag = @ApplyFlag
        """;

    private const string SelectLines = """
        SELECT x.id, x.credit_memo_id, m.dn_no AS cm_no, m.dn_dt AS cm_dt, coalesce(m.tot_dn_amt, 0) AS tot_dn_amt, x.cls_dt, x.cls_amt,
               x.credit_amt, x.fx_diff_base_amt
        FROM sd_cm_clear x
        JOIN sd_sales_invoice m ON m.id = x.credit_memo_id
        WHERE x.company_id = @CompanyId AND x.cm_apply_id = @Id
        ORDER BY x.id
        """;

    private const string SelectCreditMemos = """
        SELECT id AS credit_memo_id, dn_no, dn_dt, -coalesce(tot_dn_amt, 0) AS tot_dn_amt, -bal_amt AS credit_amt
        FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND customer_id = @CustomerId AND type = 'CM' AND coalesce(status, 'OP') <> 'VO'
          AND currency_code = @CurrencyCode AND bal_amt < 0
        ORDER BY dn_dt, dn_no
        """;

    private const string SelectAvailableCredit = """
        SELECT -coalesce(sum(bal_amt), 0) FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND customer_id = @CustomerId AND type = 'CM' AND coalesce(status, 'OP') <> 'VO'
        """;

    private const string SelectHistory = """
        SELECT x.id, s.id AS sales_invoice_id, s.dn_no, p.apply_flag, x.cls_dt, x.credit_memo_id, m.dn_no AS cm_no, m.dn_dt AS cm_dt,
               x.credit_amt, x.cls_amt, x.credit_amt - x.cls_amt AS remaining_amt
        FROM sd_cm_clear x
        JOIN sd_cm_apply p ON p.id = x.cm_apply_id AND p.company_id = @CompanyId
        JOIN sd_sales_invoice s ON s.id = p.sales_invoice_id AND s.company_id = @CompanyId
        JOIN sd_sales_invoice m ON m.id = x.credit_memo_id AND m.company_id = @CompanyId
        WHERE x.company_id = @CompanyId AND p.sales_invoice_id = ANY(@Ids)
        ORDER BY s.dn_no, x.cls_dt, x.id
        """;

    // In id order, so two applications of the same Credit Memos cannot deadlock; FOR UPDATE reads each row as it is after the lock
    private const string LockDocuments = """
        SELECT id, dn_no, coalesce(type, '') AS type, status, coalesce(customer_id, 0) AS customer_id, currency_code, exchange_rate,
               coalesce(tot_dn_amt, 0) AS tot_dn_amt, coalesce(bal_amt, 0) AS bal_amt
        FROM sd_sales_invoice
        WHERE company_id = @CompanyId AND id = ANY(@Ids)
        ORDER BY id
        FOR UPDATE
        """;

    private const string InsertHeader = """
        INSERT INTO sd_cm_apply (company_id, sales_invoice_id, apply_flag, total_amt, cls_dt, created_by, updated_by)
        VALUES (@CompanyId, @SalesInvoiceId, @ApplyFlag, @TotalAmt, @ClsDt, @User, @User)
        RETURNING id
        """;

    private const string UpdateHeader = """
        UPDATE sd_cm_apply SET total_amt = @TotalAmt, cls_dt = @ClsDt, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string DeleteHeader = "DELETE FROM sd_cm_apply WHERE company_id = @CompanyId AND id = @Id";

    private const string DeleteLines = "DELETE FROM sd_cm_clear WHERE company_id = @CompanyId AND cm_apply_id = @Id AND id = ANY(@Ids)";

    private const string InsertLine = """
        INSERT INTO sd_cm_clear (company_id, cm_apply_id, credit_memo_id, cls_dt, cls_amt, credit_amt, fx_diff_base_amt, created_by, updated_by)
        VALUES (@CompanyId, @Id, @CreditMemoId, @ClsDt, @ClsAmt, @CreditAmt, @FxDiffBaseAmt, @User, @User)
        """;

    private const string UpdateDocument = """
        UPDATE sd_sales_invoice
        SET bal_amt = @BalAmt, status = @Status, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @SalesInvoiceId
        """;

    public async Task<ApplyInvoiceRow?> FindInvoiceAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (forUpdate)
        {
            await transaction.Connection!.ExecuteAsync(CompanySql.Command(LockInvoice, companyId, new { Id = id }, transaction, cancellationToken));
        }
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<InvoiceRow>(
            CompanySql.Command(SelectInvoice, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToApplyInvoiceRow();
    }

    public Task<CmApplyRow?> FindHeaderAsync(
        long salesInvoiceId, string applyFlag, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<CmApplyRow>(CompanySql.Command(
            SelectHeader, companyId, new { SalesInvoiceId = salesInvoiceId, ApplyFlag = applyFlag }, transaction, cancellationToken));

    public async Task<IReadOnlyList<CmClearRow>> FindLinesAsync(
        long cmApplyId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CmClearRow>(
            CompanySql.Command(SelectLines, companyId, new { Id = cmApplyId }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<AvailableCreditMemoDto>> FindCreditMemosAsync(
        long customerId, string currencyCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<AvailableCreditMemoDto>(CompanySql.Command(
            SelectCreditMemos, companyId, new { CustomerId = customerId, CurrencyCode = currencyCode }, transaction, cancellationToken))];

    public Task<decimal> FindAvailableCreditAsync(long customerId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<decimal>(
            CompanySql.Command(SelectAvailableCredit, companyId, new { CustomerId = customerId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<CreditApplicationHistoryDto>> FindHistoryAsync(
        IReadOnlyCollection<long> salesInvoiceIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        salesInvoiceIds.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<CreditApplicationHistoryDto>(CompanySql.Command(
                SelectHistory, companyId, new { Ids = salesInvoiceIds.ToArray() }, transaction, cancellationToken))];

    public async Task<IReadOnlyList<ApplyDocument>> LockDocumentsAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : [.. await transaction.Connection!.QueryAsync<ApplyDocument>(
                CompanySql.Command(LockDocuments, companyId, new { Ids = ids.ToArray() }, transaction, cancellationToken))];

    public Task<long> InsertHeaderAsync(
        long salesInvoiceId, string applyFlag, decimal totalAmt, DateOnly clsDt, string user, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(CompanySql.Command(
            InsertHeader, companyId,
            new { SalesInvoiceId = salesInvoiceId, ApplyFlag = applyFlag, TotalAmt = totalAmt, ClsDt = clsDt, User = user },
            transaction, cancellationToken));

    public Task UpdateHeaderAsync(
        long id, decimal totalAmt, DateOnly clsDt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateHeader, companyId, new { Id = id, TotalAmt = totalAmt, ClsDt = clsDt, User = user }, transaction, cancellationToken));

    public Task DeleteHeaderAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(DeleteHeader, companyId, new { Id = id }, transaction, cancellationToken));

    public async Task WriteLinesAsync(
        long cmApplyId, IReadOnlyList<CmClear> added, IReadOnlyCollection<long> deletedLineIds, string user, long companyId,
        IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = transaction.Connection!;
        if (deletedLineIds.Count > 0)
        {
            await connection.ExecuteAsync(CompanySql.Command(
                DeleteLines, companyId, new { Id = cmApplyId, Ids = deletedLineIds.ToArray() }, transaction, cancellationToken));
        }
        await connection.ExecuteAsync(CompanySql.CommandPerRow(
            InsertLine,
            companyId,
            added.Select(l => new { Id = cmApplyId, l.CreditMemoId, l.ClsDt, l.ClsAmt, l.CreditAmt, l.FxDiffBaseAmt, User = user }),
            transaction,
            cancellationToken));
    }

    public Task UpdateDocumentsAsync(
        IReadOnlyList<DocumentBalance> documents, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.CommandPerRow(
            UpdateDocument,
            companyId,
            documents.Select(d => new { d.SalesInvoiceId, d.BalAmt, d.Status, User = user }),
            transaction,
            cancellationToken));

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record InvoiceRow(
        long Id, string DnNo, string Type, string? Status, long CustomerId, string? CustomerName, string CurrencyCode, decimal ExchangeRate,
        decimal TotDnAmt, decimal BalAmt, decimal PaidAmt, decimal AppliedAmt, DateTime UpdatedAt)
    {
        public ApplyInvoiceRow ToApplyInvoiceRow() => new(
            Id, DnNo, Type, Status, CustomerId, CustomerName, CurrencyCode, ExchangeRate, TotDnAmt, BalAmt, PaidAmt, AppliedAmt,
            new DateTimeOffset(DateTime.SpecifyKind(UpdatedAt, DateTimeKind.Utc)));
    }
}
