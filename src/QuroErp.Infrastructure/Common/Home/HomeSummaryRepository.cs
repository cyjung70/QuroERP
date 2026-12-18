using System.Data;
using Dapper;
using QuroErp.Application.Common.Home;
using QuroErp.Domain.Common.Home;

namespace QuroErp.Infrastructure.Common.Home;

/// <summary>
/// Reads of the home summary (app-shell.md 7.1, 7.2). Every read is the signed-in company's and counts documents only; the
/// indexes of Schema 0446 keep each read on the company's rows.
/// </summary>
// BC-BR-602, BC-BR-611: the stage counts and amounts read confirmed documents (confirm_status CF) only
internal sealed class HomeSummaryRepository : IHomeSummaryRepository
{
    private const string SumSalesOrders = """
        SELECT coalesce(sum(tot_base_amt), 0) FROM sd_sales_order
        WHERE company_id = @CompanyId AND so_dt BETWEEN @From AND @To AND confirm_status = 'CF'
        """;

    // S500: SO entered, RE shipping in progress (SD-BR-012)
    private const string CountOpenSalesOrders = """
        SELECT count(*) FILTER (WHERE status = 'SO')::int AS so, count(*) FILTER (WHERE status = 'RE')::int AS re
        FROM sd_sales_order
        WHERE company_id = @CompanyId AND status IN ('SO', 'RE') AND confirm_status = 'CF'
        """;

    private const string CountNegativeStock = """
        SELECT count(*)::int FROM (
            SELECT 1 FROM mm_onhand
            WHERE company_id = @CompanyId
            GROUP BY item_id, warehouse_id
            HAVING sum(onhand_qty) < 0) n
        """;

    // Invoices only: a Debit Memo lowers what is owed and is not waiting for payment
    private const string SelectOpenSupplierInvoices = """
        SELECT tot_amt, tot_base_amt, bal_amt FROM mm_supplier_invoice
        WHERE company_id = @CompanyId AND type = 'INV' AND status IN ('OP', 'PA') AND confirm_status = 'CF'
        """;

    private const string CountDraftPurchaseOrders = """
        SELECT count(*)::int FROM mm_purchase_order WHERE company_id = @CompanyId AND status = 'DR'
        """;

    private const string CountPurchaseOrdersToReceive = """
        SELECT count(*)::int FROM mm_purchase_order WHERE company_id = @CompanyId AND status IN ('PO', 'RE')
        """;

    // The open quantity of a receipt line as the supplier invoice screen reads it (MM-UC-034)
    private const string CountReceiptsToInvoice = """
        SELECT count(*)::int FROM mm_goods_receipt g
        WHERE g.company_id = @CompanyId AND coalesce(g.type, 'ITEM') = 'ITEM' AND g.confirm_status = 'CF'
          AND EXISTS (SELECT 1 FROM mm_goods_receipt_line gl
                      WHERE gl.company_id = g.company_id AND gl.goods_receipt_id = g.id
                        AND coalesce(gl.gr_qty, 0) - gl.returned_qty - gl.invoiced_qty > 0)
        """;

    // SD-BR-166: OP not billed, PB partly billed
    private const string CountShipmentsToBill = """
        SELECT count(*)::int FROM sd_shipment WHERE company_id = @CompanyId AND status IN ('OP', 'PB') AND confirm_status = 'CF'
        """;

    // SD-BR-105: OP not paid, PA partly paid; Credit Memos (CM) are not collected
    private const string CountSalesInvoicesToCollect = """
        SELECT count(*)::int FROM sd_sales_invoice WHERE company_id = @CompanyId AND type = 'IV' AND status IN ('OP', 'PA')
        """;

    // BC-BR-611: draft documents per type; the (company_id, confirm_status) indexes of Schema 0451 keep each count on the company's drafts
    private const string CountDraftDocuments = """
        SELECT (SELECT count(*) FROM sd_sales_order WHERE company_id = @CompanyId AND confirm_status = 'DR')::int AS salesorders,
               (SELECT count(*) FROM sd_shipment WHERE company_id = @CompanyId AND confirm_status = 'DR')::int AS shipments,
               (SELECT count(*) FROM mm_goods_receipt WHERE company_id = @CompanyId AND confirm_status = 'DR')::int AS goodsreceipts,
               (SELECT count(*) FROM mm_supplier_invoice WHERE company_id = @CompanyId AND confirm_status = 'DR')::int AS supplierinvoices
        """;

    public Task<HomeDraftDocumentCounts> CountDraftDocumentsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleAsync<HomeDraftDocumentCounts>(new CommandDefinition(
            CountDraftDocuments, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public Task<decimal> SumSalesOrderBaseAmtAsync(
        DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<decimal>(new CommandDefinition(
            SumSalesOrders, new { CompanyId = companyId, From = fromDt, To = toDt }, transaction, cancellationToken: cancellationToken));

    public Task<HomeOpenSalesOrderCounts> CountOpenSalesOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleAsync<HomeOpenSalesOrderCounts>(new CommandDefinition(
            CountOpenSalesOrders, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));

    public Task<int> CountNegativeStockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        CountAsync(CountNegativeStock, companyId, transaction, cancellationToken);

    public async Task<IReadOnlyList<HomeOpenInvoice>> FindOpenSupplierInvoicesAsync(
        long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<HomeOpenInvoice>(new CommandDefinition(
            SelectOpenSupplierInvoices, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken))];

    public Task<int> CountDraftPurchaseOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        CountAsync(CountDraftPurchaseOrders, companyId, transaction, cancellationToken);

    public Task<int> CountPurchaseOrdersToReceiveAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        CountAsync(CountPurchaseOrdersToReceive, companyId, transaction, cancellationToken);

    public Task<int> CountReceiptsToInvoiceAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        CountAsync(CountReceiptsToInvoice, companyId, transaction, cancellationToken);

    public Task<int> CountShipmentsToBillAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        CountAsync(CountShipmentsToBill, companyId, transaction, cancellationToken);

    public Task<int> CountSalesInvoicesToCollectAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        CountAsync(CountSalesInvoicesToCollect, companyId, transaction, cancellationToken);

    private static Task<int> CountAsync(string sql, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<int>(new CommandDefinition(
            sql, new { CompanyId = companyId }, transaction, cancellationToken: cancellationToken));
}
