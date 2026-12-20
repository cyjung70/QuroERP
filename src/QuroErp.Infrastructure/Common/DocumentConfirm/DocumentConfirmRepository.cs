using System.Data;
using Dapper;
using QuroErp.Application.Common.DocumentConfirm;
using QuroErp.Domain.Common;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Common.DocumentConfirm;

/// <summary>
/// The confirm status of sd_sales_order, sd_shipment, mm_goods_receipt and mm_supplier_invoice (Schema 0451, document-state.md 1).
/// The table name comes from a fixed list, never from a request.
/// </summary>
internal sealed class DocumentConfirmRepository : IDocumentConfirmRepository
{
    // BC-BR-605: DR → CF with the last confirmation; only a draft of the company changes
    private const string MarkConfirmed = """
        UPDATE {0}
        SET confirm_status = 'CF', confirmed_at = now(), confirmed_by = @User, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND confirm_status = 'DR'
        """;

    // BC-BR-608: CF → DR; the last confirmation is cleared. Only a confirmed document of the company changes
    private const string MarkDraft = """
        UPDATE {0}
        SET confirm_status = 'DR', confirmed_at = NULL, confirmed_by = NULL, updated_at = now(), updated_by = @User
        WHERE company_id = @CompanyId AND id = @Id AND confirm_status = 'CF'
        """;

    // BC-BR-607, document-state.md 4: next-stage documents, drafts included. The order is the order the screen reads them in
    private const string NextOfSalesOrder = """
        SELECT 'SHIPMENT' AS type, s.ship_no AS docno
        FROM sd_shipment s
        WHERE s.company_id = @CompanyId AND s.status <> 'VO'
          AND (s.sales_order_id = @Id
               OR EXISTS (SELECT 1 FROM sd_shipment_line sl JOIN sd_sales_order_line ol ON ol.id = sl.sales_order_line_id
                          WHERE sl.shipment_id = s.id AND ol.sales_order_id = @Id))
        UNION ALL
        SELECT 'SALES_INVOICE', i.dn_no
        FROM sd_sales_invoice i
        WHERE i.company_id = @CompanyId AND coalesce(i.status, '') <> 'VO'
          AND (i.sales_order_id = @Id
               OR EXISTS (SELECT 1 FROM sd_sales_invoice_line il JOIN sd_sales_order_line ol ON ol.id = il.sales_order_line_id
                          WHERE il.sales_invoice_id = i.id AND ol.sales_order_id = @Id))
        LIMIT 1
        """;

    // The shipment's own SHIP_AND_BILL invoice is part of its confirmation, and the invoice a BILL_THEN_SHIP line ships is its source
    private const string NextOfShipment = """
        SELECT 'SALES_INVOICE' AS type, i.dn_no AS docno
        FROM sd_shipment s
        JOIN sd_shipment_line sl ON sl.shipment_id = s.id
        JOIN sd_sales_invoice_line il ON il.shipment_line_id = sl.id
        JOIN sd_sales_invoice i ON i.id = il.sales_invoice_id
        WHERE s.company_id = @CompanyId AND s.id = @Id AND coalesce(i.status, '') <> 'VO'
          AND NOT (s.billing_flow = 'SHIP_AND_BILL' AND i.id = s.sales_invoice_id)
          AND il.id IS DISTINCT FROM sl.sales_invoice_line_id
        LIMIT 1
        """;

    private const string NextOfGoodsReceipt = """
        SELECT 'SUPPLIER_INVOICE' AS type, si.invoice_no AS docno
        FROM mm_supplier_invoice si
        WHERE si.company_id = @CompanyId AND si.status <> 'VO'
          AND EXISTS (SELECT 1 FROM mm_supplier_invoice_line sil JOIN mm_goods_receipt_line gl ON gl.id = sil.goods_receipt_line_id
                      WHERE sil.supplier_invoice_id = si.id AND gl.goods_receipt_id = @Id)
        UNION ALL
        SELECT 'VENDOR_RETURN', vr.return_no
        FROM mm_vendor_return vr
        WHERE vr.company_id = @CompanyId AND vr.status <> 'VO' AND vr.goods_receipt_id = @Id
        LIMIT 1
        """;

    private const string NextOfSupplierInvoice = """
        SELECT 'AP_PAYMENT' AS type, p.cls_ap_no AS docno
        FROM mm_ap_clear c JOIN mm_ap_payment p ON p.id = c.ap_payment_id
        WHERE c.company_id = @CompanyId AND c.supplier_invoice_id = @Id
        ORDER BY p.cls_dt, p.id
        LIMIT 1
        """;

    private const string SelectCloseYearMonth = "SELECT close_year_month FROM bc_company WHERE id = @CompanyId";

    private const string SelectBusinessPlace = "SELECT business_place_id FROM {0} WHERE company_id = @CompanyId AND id = @Id";

    public async Task<bool> MarkConfirmedAsync(
        ConfirmableDocument document, long id, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Sql(MarkConfirmed, document), companyId, new { Id = id, User = user }, transaction, cancellationToken)) == 1;

    public async Task<bool> MarkDraftAsync(
        ConfirmableDocument document, long id, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Sql(MarkDraft, document), companyId, new { Id = id, User = user }, transaction, cancellationToken)) == 1;

    public async Task<NextDocument?> FindNextDocumentAsync(
        ConfirmableDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var sql = document switch
        {
            ConfirmableDocument.SalesOrder => NextOfSalesOrder,
            ConfirmableDocument.Shipment => NextOfShipment,
            ConfirmableDocument.GoodsReceipt => NextOfGoodsReceipt,
            ConfirmableDocument.SupplierInvoice => NextOfSupplierInvoice,
            _ => throw new ArgumentOutOfRangeException(nameof(document), document, null),
        };
        var row = await transaction.Connection!.QueryFirstOrDefaultAsync<NextRow>(CompanySql.Command(
            sql, companyId, new { Id = id }, transaction, cancellationToken));
        return row is null ? null : new NextDocument(row.Type, row.DocNo);
    }

    public Task<string?> FindCloseYearMonthAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<string?>(CompanySql.Command(
            SelectCloseYearMonth, companyId, null, transaction, cancellationToken));

    public Task<long?> FindBusinessPlaceIdAsync(
        ConfirmableDocument document, long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long?>(CompanySql.Command(
            Sql(SelectBusinessPlace, document), companyId, new { Id = id }, transaction, cancellationToken));

    private static string Sql(string format, ConfirmableDocument document) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Table(document));

    private static string Table(ConfirmableDocument document) => document switch
    {
        ConfirmableDocument.SalesOrder => "sd_sales_order",
        ConfirmableDocument.Shipment => "sd_shipment",
        ConfirmableDocument.GoodsReceipt => "mm_goods_receipt",
        ConfirmableDocument.SupplierInvoice => "mm_supplier_invoice",
        _ => throw new ArgumentOutOfRangeException(nameof(document), document, null),
    };

    private sealed record NextRow(string Type, string DocNo);
}
