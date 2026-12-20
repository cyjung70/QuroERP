using System.Data;
using Dapper;
using QuroErp.Application.Mm.Reports;
using QuroErp.Domain.Mm.Inventory;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Reports;

/// <summary>
/// Reads of the item transaction report (MM-UC-025, MM-BR-819): the item's lines of nine document types dated in the period, stored
/// values only (the signs and sums are ItemTransactionRules'). Every read is the signed-in company's.
/// </summary>
internal sealed class ItemTransactionRepository : IItemTransactionRepository
{
    private const string SelectItem = """
        SELECT id AS item_id, item_cd, item_name FROM bc_item WHERE id = @ItemId AND company_id = @CompanyId
        """;

    // Void left out: a cancelled purchase order (CN, MM-BR-023) and a draft without its number, a goods receipt of total 0
    // (VO, MM-BR-105), a void shipment, invoice or Credit Memo (VO). A migrated order without a date counts from its creation.
    // A stock transfer line gives two lines: the sending warehouse (outbound) and the receiving one.
    private const string SelectLines = """
        SELECT 'PO' AS type, p.id AS doc_id, p.po_no AS doc_no, coalesce(p.po_dt, p.created_at::date) AS doc_dt, v.v_name AS partner_name,
               w.warehouse_code, p.currency_code, coalesce(l.po_qty, 0) AS qty, coalesce(l.po_amt, 0) AS amount, false AS outbound,
               0::numeric AS price, 0::numeric AS dc_rate
          FROM mm_purchase_order p
          JOIN mm_purchase_order_line l ON l.purchase_order_id = p.id AND l.company_id = p.company_id
          LEFT JOIN bc_vendor v ON v.id = p.vendor_id AND v.company_id = p.company_id
          LEFT JOIN bc_warehouse w ON w.id = p.warehouse_id AND w.company_id = p.company_id
         WHERE p.company_id = @CompanyId AND l.item_id = @ItemId AND coalesce(p.status, 'PO') NOT IN ('CN', 'DR')
           AND coalesce(p.po_dt, p.created_at::date) BETWEEN @From AND @To
        UNION ALL
        SELECT 'GR', g.id, g.gr_no, g.gr_dt, v.v_name, w.warehouse_code, g.currency_code, coalesce(l.gr_qty, 0), coalesce(l.gr_amt, 0),
               false, 0, 0
          FROM mm_goods_receipt g
          JOIN mm_goods_receipt_line l ON l.goods_receipt_id = g.id AND l.company_id = g.company_id
          LEFT JOIN bc_vendor v ON v.id = g.vendor_id AND v.company_id = g.company_id
          LEFT JOIN bc_warehouse w ON w.id = g.warehouse_id AND w.company_id = g.company_id
         WHERE g.company_id = @CompanyId AND l.item_id = @ItemId AND coalesce(g.tot_gr_amt, 0) <> 0 AND g.confirm_status = 'CF'
           AND g.gr_dt BETWEEN @From AND @To
        UNION ALL
        SELECT 'UR', u.id, u.ur_no, u.ur_dt, NULL, w.warehouse_code, NULL, coalesce(l.ur_qty, 0), coalesce(l.ur_amt, 0), false, 0, 0
          FROM mm_unplanned_receipt u
          JOIN mm_unplanned_receipt_line l ON l.unplanned_receipt_id = u.id AND l.company_id = u.company_id
          LEFT JOIN bc_warehouse w ON w.id = u.warehouse_id AND w.company_id = u.company_id
         WHERE u.company_id = @CompanyId AND l.item_id = @ItemId AND u.ur_dt BETWEEN @From AND @To
        UNION ALL
        SELECT 'TR', t.id, t.transfer_no, t.transfer_dt, NULL, w.warehouse_code, NULL, l.qty, coalesce(l.amt, 0), side.outbound, 0, 0
          FROM mm_stock_transfer t
          JOIN mm_stock_transfer_line l ON l.stock_transfer_id = t.id AND l.company_id = t.company_id
          CROSS JOIN (VALUES (true), (false)) AS side (outbound)
          LEFT JOIN bc_warehouse w ON w.company_id = t.company_id
                                  AND w.id = CASE WHEN side.outbound THEN t.from_warehouse_id ELSE t.to_warehouse_id END
         WHERE t.company_id = @CompanyId AND l.item_id = @ItemId AND t.transfer_dt BETWEEN @From AND @To
        UNION ALL
        SELECT 'SO', o.id, o.so_no, coalesce(o.so_dt, o.created_at::date), c.c_name, NULL, o.currency_code, coalesce(l.so_qty, 0),
               coalesce(l.so_amt, 0), false, 0, 0
          FROM sd_sales_order o
          JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
          LEFT JOIN bc_customer c ON c.id = o.customer_id AND c.company_id = o.company_id
         WHERE o.company_id = @CompanyId AND l.item_id = @ItemId AND coalesce(o.so_dt, o.created_at::date) BETWEEN @From AND @To
           AND o.confirm_status = 'CF'
        UNION ALL
        SELECT 'SH', s.id, s.ship_no, s.ship_dt, c.c_name, w.warehouse_code, s.currency_code, coalesce(l.ship_qty, 0), NULL, false,
               coalesce(l.ship_prc, 0), coalesce(l.dc_rate, 0)
          FROM sd_shipment s
          JOIN sd_shipment_line l ON l.shipment_id = s.id AND l.company_id = s.company_id
          LEFT JOIN bc_customer c ON c.id = s.customer_id AND c.company_id = s.company_id
          LEFT JOIN bc_warehouse w ON w.id = s.warehouse_id AND w.company_id = s.company_id
         WHERE s.company_id = @CompanyId AND l.item_id = @ItemId AND coalesce(s.status, '') <> 'VO' AND s.confirm_status = 'CF'
           AND s.ship_dt BETWEEN @From AND @To
        UNION ALL
        SELECT CASE WHEN d.type = 'CM' THEN 'CM' ELSE 'IV' END, d.id, d.dn_no, d.dn_dt, c.c_name, w.warehouse_code, d.currency_code,
               coalesce(l.dn_qty, 0), coalesce(l.dn_amt, 0), false, 0, 0
          FROM sd_sales_invoice d
          JOIN sd_sales_invoice_line l ON l.sales_invoice_id = d.id AND l.company_id = d.company_id
          LEFT JOIN bc_customer c ON c.id = d.customer_id AND c.company_id = d.company_id
          LEFT JOIN bc_warehouse w ON w.id = d.warehouse_id AND w.company_id = d.company_id
         WHERE d.company_id = @CompanyId AND l.item_id = @ItemId AND coalesce(d.status, '') <> 'VO'
           AND d.dn_dt BETWEEN @From AND @To
        UNION ALL
        SELECT 'CT', k.id, k.ct_no, k.ct_dt, NULL, w.warehouse_code, NULL, coalesce(l.dif_qty, 0), coalesce(l.dif_amt, 0), false, 0, 0
          FROM mm_stock_count k
          JOIN mm_stock_count_line l ON l.stock_count_id = k.id AND l.company_id = k.company_id
          LEFT JOIN bc_warehouse w ON w.id = k.warehouse_id AND w.company_id = k.company_id
         WHERE k.company_id = @CompanyId AND l.item_id = @ItemId AND k.ct_dt BETWEEN @From AND @To
        """;

    public async Task<ItemTransactionItem?> FindItemAsync(
        long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.QuerySingleOrDefaultAsync<ItemTransactionItem>(
            CompanySql.Command(SelectItem, companyId, new { ItemId = itemId }, transaction, cancellationToken));

    public async Task<IReadOnlyList<ItemTransactionLine>> FindLinesAsync(
        long itemId, ItemTransactionPeriod period, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [
            .. (await transaction.Connection!.QueryAsync<LineRow>(CompanySql.Command(
                    SelectLines, companyId, new { ItemId = itemId, period.From, period.To }, transaction, cancellationToken)))
                .Select(r => new ItemTransactionLine(
                    r.Type, r.DocId, r.DocNo, r.DocDt, r.PartnerName, r.WarehouseCode, r.CurrencyCode, r.Qty, r.Amount, r.Outbound, r.Price,
                    r.DcRate)),
        ];

    private sealed record LineRow(
        string Type, long DocId, string? DocNo, DateOnly DocDt, string? PartnerName, string? WarehouseCode, string? CurrencyCode,
        decimal Qty, decimal? Amount, bool Outbound, decimal Price, decimal DcRate);
}
