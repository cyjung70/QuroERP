using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the sales analysis (SD-UC-011 to SD-UC-018, SD-UC-022). Every read is the signed-in company's.</summary>
internal sealed class SalesAnalysisRepository : ISalesAnalysisRepository
{
    // The item conditions of the filter; a line without an item counts as an item in use
    private const string ItemConditions = """
          AND (@ItemType::varchar IS NULL OR i.type = @ItemType)
          AND (@ItemClass::varchar IS NULL OR i.class = @ItemClass)
          AND (@Valid::varchar IS NULL OR coalesce(i.valid_flag, 'Y') = @Valid)
          AND (@ItemCdPrefix::varchar IS NULL OR starts_with(upper(i.item_cd), @ItemCdPrefix))
        """;

    // SD-BR-951: invoice and Credit Memo lines dated in the period, void left out. Every other type than CM counts as an invoice.
    private const string SelectLines = $"""
        SELECT d.id AS sales_invoice_id, l.id AS sales_invoice_line_id, CASE WHEN d.type = 'CM' THEN 'CM' ELSE 'IV' END AS type,
               d.dn_no, d.dn_dt, coalesce(d.customer_id, 0) AS customer_id, coalesce(c.c_name, '') AS customer_name,
               c.rep AS customer_rep, d.rep, l.item_id, i.item_cd, coalesce(l.item_name, i.item_name) AS item_name, i.class AS item_class,
               coalesce(l.dn_qty, 0) AS qty, coalesce(l.dn_prc, 0) AS price, coalesce(l.dn_amt, 0) AS amount, l.supply_amt,
               d.currency_code, d.exchange_rate
        FROM sd_sales_invoice d
        JOIN sd_sales_invoice_line l ON l.sales_invoice_id = d.id AND l.company_id = d.company_id
        LEFT JOIN bc_customer c ON c.id = d.customer_id AND c.company_id = d.company_id
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = d.company_id
        WHERE d.company_id = @CompanyId
          AND coalesce(d.status, '') <> 'VO'
          AND d.dn_dt BETWEEN @From AND @To
          AND (@CNamePrefix::varchar IS NULL OR starts_with(upper(c.c_name), @CNamePrefix))
          AND (@CustomerIds::bigint[] IS NULL OR d.customer_id = ANY(@CustomerIds))
          AND (@ItemId::bigint IS NULL OR l.item_id = @ItemId)
        {ItemConditions}
        ORDER BY l.id
        """;

    // SD-BR-956: the order lines by order date (a migrated order without one counts from its creation)
    private const string SelectOrderLines = $"""
        SELECT i.class AS item_class, coalesce(l.so_qty, 0) AS qty, coalesce(l.so_amt, 0) AS amount, l.supply_amt, o.currency_code,
               o.exchange_rate
        FROM sd_sales_order o
        JOIN sd_sales_order_line l ON l.sales_order_id = o.id AND l.company_id = o.company_id
        LEFT JOIN bc_item i ON i.id = l.item_id AND i.company_id = o.company_id
        WHERE o.company_id = @CompanyId
          AND o.confirm_status = 'CF'
          AND coalesce(o.so_dt, o.created_at::date) BETWEEN @From AND @To
        {ItemConditions}
        ORDER BY l.id
        """;

    // SD-BR-957: the items with their stock over every warehouse, location and lot
    private const string SelectItems = $"""
        SELECT i.id AS item_id, i.item_cd, i.item_name, i.class AS item_class, i.valid_flag,
               coalesce((SELECT sum(o.onhand_qty) FROM mm_onhand o WHERE o.company_id = i.company_id AND o.item_id = i.id), 0) AS onhand_qty
        FROM bc_item i
        WHERE i.company_id = @CompanyId
        {ItemConditions}
        ORDER BY i.item_cd
        """;

    private const string SelectCustomerNames = """
        SELECT c_name FROM bc_customer WHERE company_id = @CompanyId AND id = ANY(@CustomerIds) ORDER BY c_name
        """;

    private const string SelectItemCode = "SELECT item_cd FROM bc_item WHERE id = @ItemId AND company_id = @CompanyId";

    public async Task<IReadOnlyList<SalesLine>> FindLinesAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesLine>(
            CompanySql.Command(SelectLines, companyId, Parameters(filter), transaction, cancellationToken))];

    public async Task<IReadOnlyList<SalesOrderClassLine>> FindOrderLinesAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesOrderClassLine>(
            CompanySql.Command(SelectOrderLines, companyId, Parameters(filter), transaction, cancellationToken))];

    public async Task<IReadOnlyList<SalesItem>> FindItemsAsync(
        SalesLineFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<SalesItem>(
            CompanySql.Command(SelectItems, companyId, Parameters(filter), transaction, cancellationToken))];

    public async Task<IReadOnlyList<string>> FindCustomerNamesAsync(
        IReadOnlyList<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<string>(CompanySql.Command(
            SelectCustomerNames, companyId, new { CustomerIds = customerIds.ToArray() }, transaction, cancellationToken))];

    public Task<string?> FindItemCodeAsync(long itemId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<string?>(
            CompanySql.Command(SelectItemCode, companyId, new { ItemId = itemId }, transaction, cancellationToken));

    private static object Parameters(SalesLineFilter filter) => new
    {
        filter.From,
        filter.To,
        filter.CNamePrefix,
        CustomerIds = filter.CustomerIds?.ToArray(),
        filter.ItemType,
        filter.ItemClass,
        filter.Valid,
        filter.ItemCdPrefix,
        filter.ItemId,
    };
}
