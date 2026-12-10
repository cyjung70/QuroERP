using System.Data;
using Dapper;
using QuroErp.Application.Sd.Reports;
using QuroErp.Domain.Sd.Reports;

namespace QuroErp.Infrastructure.Sd.Reports;

/// <summary>Reads of the customer center (SD-UC-046). Every read is the signed-in company's.</summary>
internal sealed class CustomerCenterRepository : ICustomerCenterRepository
{
    // SD-BR-812: the company's customers whose name starts with the prefix, whose phone 1–3 and address 1–2 contain the parts (any
    // case), of the use flag; the first @Rows by customer name
    private const string SelectCustomers = """
        SELECT c.id AS customer_id, c.c_name, nullif(trim(c.currency_code), '') AS currency_code, c.phone1, c.phone2, c.rep, c.addr1,
               c.addr2, c.city, c.state, c.zip_code, c.fax_no, c.contact
        FROM bc_customer c
        WHERE c.company_id = @CompanyId
          AND (@NamePattern::text IS NULL OR c.c_name ILIKE @NamePattern ESCAPE '\')
          AND (@PhonePattern::text IS NULL
               OR c.phone1 ILIKE @PhonePattern ESCAPE '\' OR c.phone2 ILIKE @PhonePattern ESCAPE '\'
               OR c.phone3 ILIKE @PhonePattern ESCAPE '\')
          AND (@AddressPattern::text IS NULL
               OR c.addr1 ILIKE @AddressPattern ESCAPE '\' OR c.addr2 ILIKE @AddressPattern ESCAPE '\')
          AND (@Valid::text IS NULL OR coalesce(c.valid_flag, 'Y') = @Valid)
        ORDER BY c.c_name, c.id
        LIMIT @Rows
        """;

    // SD-BR-308: the current balance (bal_amt) of each invoice and Credit Memo of the customers, void ones left out
    private const string SelectInvoices = """
        SELECT s.customer_id, coalesce(s.status, '') AS status, coalesce(s.bal_amt, 0) AS bal_amt
        FROM sd_sales_invoice s
        WHERE s.company_id = @CompanyId
          AND s.customer_id = ANY(@CustomerIds)
          AND coalesce(s.status, '') <> 'VO'
          AND coalesce(s.bal_amt, 0) <> 0
        ORDER BY s.id
        """;

    public async Task<IReadOnlyList<CustomerCenterCustomer>> FindCustomersAsync(
        CustomerCenterFilter filter, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CustomerCenterCustomer>(new CommandDefinition(SelectCustomers, new
        {
            CompanyId = companyId,
            NamePattern = filter.NamePrefix is null ? null : EscapeLike(filter.NamePrefix) + "%",
            PhonePattern = filter.Phone is null ? null : "%" + EscapeLike(filter.Phone) + "%",
            AddressPattern = filter.Address is null ? null : "%" + EscapeLike(filter.Address) + "%",
            filter.Valid,
            filter.Rows,
        }, transaction, cancellationToken: cancellationToken))];

    public async Task<IReadOnlyList<CustomerCenterInvoice>> FindInvoicesAsync(
        IReadOnlyCollection<long> customerIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        [.. await transaction.Connection!.QueryAsync<CustomerCenterInvoice>(new CommandDefinition(
            SelectInvoices, new { CompanyId = companyId, CustomerIds = customerIds.ToArray() }, transaction, cancellationToken: cancellationToken))];

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
