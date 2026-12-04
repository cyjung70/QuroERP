using System.Data;
using Dapper;
using QuroErp.Application.Bc.Tax;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Tax;

internal sealed class TaxRepository : ITaxRepository
{
    private const string SelectTaxCodes = """
        SELECT id, tax_code, tax_kind, rate, tax_area_id, price_included, use_yn
        FROM bc_tax_code
        WHERE company_id = @CompanyId AND id = ANY(@Ids)
        ORDER BY id
        """;

    private const string SelectTaxAreaRates = """
        SELECT effective_from, rate FROM bc_tax_area_rate WHERE company_id = @CompanyId AND tax_area_id = @TaxAreaId ORDER BY effective_from
        """;

    private const string SelectExemptions = """
        SELECT certificate_no, state_code, valid_to
        FROM sd_customer_tax_exemption
        WHERE company_id = @CompanyId AND customer_id = @CustomerId AND state_code = @StateCode
        ORDER BY certificate_no
        """;

    public async Task<IReadOnlyList<TaxCodeRow>> FindTaxCodesAsync(
        IReadOnlyCollection<long> ids, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<TaxCodeRow>(CompanySql.Command(
            SelectTaxCodes, companyId, new { Ids = ids.ToArray() }, transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<TaxAreaRateRow>> FindTaxAreaRatesAsync(
        long taxAreaId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<TaxAreaRateRow>(CompanySql.Command(
            SelectTaxAreaRates, companyId, new { TaxAreaId = taxAreaId }, transaction, cancellationToken))).AsList();

    public async Task<IReadOnlyList<TaxExemptionRow>> FindExemptionsAsync(
        long customerId, string stateCode, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<TaxExemptionRow>(CompanySql.Command(
            SelectExemptions, companyId, new { CustomerId = customerId, StateCode = stateCode }, transaction, cancellationToken))).AsList();
}
