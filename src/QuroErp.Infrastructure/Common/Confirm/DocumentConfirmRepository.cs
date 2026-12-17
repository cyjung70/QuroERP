using System.Data;
using Dapper;
using QuroErp.Application.Common.Confirm;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.Confirm;

/// <summary>
/// Confirm status of the four document headers (document-state.md 1). The table is chosen from a fixed list, never from the
/// request (quro-dapper: no SQL built from input).
/// </summary>
internal sealed class DocumentConfirmRepository : IDocumentConfirmRepository
{
    private const string SetSalesOrderDraft = """
        UPDATE sd_sales_order SET confirm_status = 'DR', confirmed_at = NULL, confirmed_by = NULL
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SetShipmentDraft = """
        UPDATE sd_shipment SET confirm_status = 'DR', confirmed_at = NULL, confirmed_by = NULL
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SetGoodsReceiptDraft = """
        UPDATE mm_goods_receipt SET confirm_status = 'DR', confirmed_at = NULL, confirmed_by = NULL
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SetSupplierInvoiceDraft = """
        UPDATE mm_supplier_invoice SET confirm_status = 'DR', confirmed_at = NULL, confirmed_by = NULL
        WHERE company_id = @CompanyId AND id = @Id
        """;

    private const string SalesOrderStatus = "SELECT confirm_status FROM sd_sales_order WHERE company_id = @CompanyId AND id = @Id";

    private const string ShipmentStatus = "SELECT confirm_status FROM sd_shipment WHERE company_id = @CompanyId AND id = @Id";

    private const string GoodsReceiptStatus = "SELECT confirm_status FROM mm_goods_receipt WHERE company_id = @CompanyId AND id = @Id";

    private const string SupplierInvoiceStatus = "SELECT confirm_status FROM mm_supplier_invoice WHERE company_id = @CompanyId AND id = @Id";

    private const string SalesOrderDrafts =
        "SELECT so_no FROM sd_sales_order WHERE company_id = @CompanyId AND id = ANY(@Ids) AND confirm_status = 'DR' ORDER BY so_no";

    private const string ShipmentDrafts =
        "SELECT ship_no FROM sd_shipment WHERE company_id = @CompanyId AND id = ANY(@Ids) AND confirm_status = 'DR' ORDER BY ship_no";

    private const string GoodsReceiptDrafts =
        "SELECT gr_no FROM mm_goods_receipt WHERE company_id = @CompanyId AND id = ANY(@Ids) AND confirm_status = 'DR' ORDER BY gr_no";

    private const string SupplierInvoiceDrafts =
        "SELECT invoice_no FROM mm_supplier_invoice WHERE company_id = @CompanyId AND id = ANY(@Ids) AND confirm_status = 'DR' ORDER BY invoice_no";

    private const string SalesOrderDraftNos = """
        SELECT DISTINCT h.so_no
        FROM sd_sales_order_line l JOIN sd_sales_order h ON h.id = l.sales_order_id AND h.company_id = l.company_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids) AND h.confirm_status = 'DR'
        ORDER BY h.so_no
        """;

    private const string ShipmentDraftNos = """
        SELECT DISTINCT h.ship_no
        FROM sd_shipment_line l JOIN sd_shipment h ON h.id = l.shipment_id AND h.company_id = l.company_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids) AND h.confirm_status = 'DR'
        ORDER BY h.ship_no
        """;

    private const string GoodsReceiptDraftNos = """
        SELECT DISTINCT h.gr_no
        FROM mm_goods_receipt_line l JOIN mm_goods_receipt h ON h.id = l.goods_receipt_id AND h.company_id = l.company_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids) AND h.confirm_status = 'DR'
        ORDER BY h.gr_no
        """;

    private const string SupplierInvoiceDraftNos = """
        SELECT DISTINCT h.invoice_no
        FROM mm_supplier_invoice_line l JOIN mm_supplier_invoice h ON h.id = l.supplier_invoice_id AND h.company_id = l.company_id
        WHERE l.company_id = @CompanyId AND l.id = ANY(@Ids) AND h.confirm_status = 'DR'
        ORDER BY h.invoice_no
        """;

    public Task SetDraftAsync(ConfirmDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteAsync(CompanySql.Command(
            document switch
            {
                ConfirmDocument.SalesOrder => SetSalesOrderDraft,
                ConfirmDocument.Shipment => SetShipmentDraft,
                ConfirmDocument.GoodsReceipt => SetGoodsReceiptDraft,
                ConfirmDocument.SupplierInvoice => SetSupplierInvoiceDraft,
                _ => throw new ArgumentOutOfRangeException(nameof(document)),
            },
            companyId, new { Id = id }, transaction, cancellationToken));

    public Task<string?> FindStatusAsync(
        ConfirmDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(CompanySql.Command(
            document switch
            {
                ConfirmDocument.SalesOrder => SalesOrderStatus,
                ConfirmDocument.Shipment => ShipmentStatus,
                ConfirmDocument.GoodsReceipt => GoodsReceiptStatus,
                ConfirmDocument.SupplierInvoice => SupplierInvoiceStatus,
                _ => throw new ArgumentOutOfRangeException(nameof(document)),
            },
            companyId, new { Id = id }, transaction, cancellationToken));

    public Task<IReadOnlyList<string>> FindDraftNosAsync(
        ConfirmDocument document, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryNosAsync(
            document switch
            {
                ConfirmDocument.SalesOrder => SalesOrderDrafts,
                ConfirmDocument.Shipment => ShipmentDrafts,
                ConfirmDocument.GoodsReceipt => GoodsReceiptDrafts,
                ConfirmDocument.SupplierInvoice => SupplierInvoiceDrafts,
                _ => throw new ArgumentOutOfRangeException(nameof(document)),
            },
            ids, companyId, transaction, cancellationToken);

    public Task<IReadOnlyList<string>> FindDraftNosByLinesAsync(
        ConfirmDocument document, IReadOnlyCollection<long> lineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        QueryNosAsync(
            document switch
            {
                ConfirmDocument.SalesOrder => SalesOrderDraftNos,
                ConfirmDocument.Shipment => ShipmentDraftNos,
                ConfirmDocument.GoodsReceipt => GoodsReceiptDraftNos,
                ConfirmDocument.SupplierInvoice => SupplierInvoiceDraftNos,
                _ => throw new ArgumentOutOfRangeException(nameof(document)),
            },
            lineIds, companyId, transaction, cancellationToken);

    private static async Task<IReadOnlyList<string>> QueryNosAsync(
        string sql, IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : (await transaction.Connection!.QueryAsync<string>(CompanySql.Command(
                sql, companyId, new { Ids = ids.Distinct().ToArray() }, transaction, cancellationToken))).AsList();
}
