using System.Data;
using Dapper;
using QuroErp.Application.Mm.Vendors;
using QuroErp.Domain.Mm.Vendors;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Mm.Vendors;

/// <summary>Vendors of the signed-in company (TASK-CORE-096): the name, which is the vendor code, is unique per company.</summary>
internal sealed class VendorRepository : IVendorRepository
{
    // MM-BR-858: the unpaid balance. Goods receipts no longer carry one (TASK-MM-007, MM-BR-112); it is 0 until supplier
    // invoices hold the balance (MM-BR-755)
    private const string Columns = """
        v.id, v.v_name, v.contact, v.contact2, v.phone1, v.phone2, v.phone3, v.fax_no, v.email, v.terms, v.valid_flag, v.remarks,
        v.addr1, v.addr2, v.city, v.state, v.country, v.zip_code, v.ship_addr1, v.ship_addr2, v.ship_city, v.ship_state,
        v.ship_country, v.ship_zip_code, v.vendor_price, v.currency_code, v.tax_code_id, v.tax_party_type, v.business_reg_no,
        v.ceo_name, v.business_type, v.business_item, v.created_at, v.created_by, v.updated_at, v.updated_by,
        0::numeric AS bal_amt,
        t.tax_code, v.tax_included
        """;

    // The company's vendors; the statements add their conditions with AND
    private const string From = " FROM bc_vendor v LEFT JOIN bc_tax_code t ON t.id = v.tax_code_id WHERE v.company_id = @CompanyId";

    private const string SelectById = "SELECT " + Columns + From + " AND v.id = @Id";

    private const string SelectByIdForUpdate = SelectById + " FOR UPDATE OF v";

    private const string SelectNameExists =
        "SELECT EXISTS (SELECT 1 FROM bc_vendor WHERE company_id = @CompanyId AND v_name = @VName)";

    private const string SelectExistingNames = "SELECT v_name FROM bc_vendor WHERE company_id = @CompanyId AND v_name = ANY(@VNames)";

    private const string SelectNamesByBusinessRegNo = """
        SELECT v_name FROM bc_vendor
        WHERE company_id = @CompanyId AND business_reg_no = @BusinessRegNo AND (@ExceptId::bigint IS NULL OR id <> @ExceptId)
        ORDER BY v_name
        """;

    private const string SelectNext = "SELECT " + Columns + From + """

          AND v.v_name > (SELECT v_name FROM bc_vendor WHERE company_id = @CompanyId AND id = @Id)
        ORDER BY v.v_name
        LIMIT 1
        """;

    private const string SelectPrevious = "SELECT " + Columns + From + """

          AND v.v_name < (SELECT v_name FROM bc_vendor WHERE company_id = @CompanyId AND id = @Id)
        ORDER BY v.v_name DESC
        LIMIT 1
        """;

    private const string SearchCondition = """
          AND (@NamePattern::text IS NULL OR v.v_name ILIKE @NamePattern ESCAPE '\')
          AND (@ValidFlag::text IS NULL OR v.valid_flag = @ValidFlag)
        """;

    private const string Search = "SELECT " + Columns + From + " " + SearchCondition + """

        ORDER BY v.v_name
        LIMIT @Limit OFFSET @Offset
        """;

    private const string Count = "SELECT count(*) FROM bc_vendor v WHERE v.company_id = @CompanyId " + SearchCondition;

    private const string Insert = """
        INSERT INTO bc_vendor (company_id, v_name, contact, contact2, phone1, phone2, phone3, fax_no, email, terms, valid_flag,
                               remarks, addr1, addr2, city, state, country, zip_code, ship_addr1, ship_addr2, ship_city, ship_state, ship_country,
                               ship_zip_code, vendor_price, currency_code, tax_code_id, tax_party_type, business_reg_no, ceo_name,
                               business_type, business_item, tax_included, created_by, updated_by)
        VALUES (@CompanyId, @VName, @Contact, @Contact2, @Phone1, @Phone2, @Phone3, @FaxNo, @Email, @Terms, @ValidFlag,
                @Remarks, @Addr1, @Addr2, @City, @State, @Country, @ZipCode, @ShipAddr1, @ShipAddr2, @ShipCity, @ShipState, @ShipCountry,
                @ShipZipCode, @VendorPrice, @CurrencyCode, @TaxCodeId, @TaxPartyType, @BusinessRegNo, @CeoName,
                @BusinessType, @BusinessItem, @TaxIncluded, @UserId, @UserId)
        RETURNING id
        """;

    // The name never changes (MM-BR-852)
    private const string Update = """
        UPDATE bc_vendor
        SET contact = @Contact, contact2 = @Contact2, phone1 = @Phone1, phone2 = @Phone2, phone3 = @Phone3, fax_no = @FaxNo,
            email = @Email, terms = @Terms, valid_flag = @ValidFlag, remarks = @Remarks, addr1 = @Addr1, addr2 = @Addr2, city = @City,
            state = @State, country = @Country, zip_code = @ZipCode, ship_addr1 = @ShipAddr1, ship_addr2 = @ShipAddr2,
            ship_city = @ShipCity, ship_state = @ShipState, ship_country = @ShipCountry, ship_zip_code = @ShipZipCode,
            vendor_price = @VendorPrice, currency_code = @CurrencyCode, tax_code_id = @TaxCodeId, tax_party_type = @TaxPartyType,
            business_reg_no = @BusinessRegNo, ceo_name = @CeoName, business_type = @BusinessType, business_item = @BusinessItem,
            tax_included = @TaxIncluded, updated_at = now(), updated_by = @UserId
        WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt
        """;

    private const string Delete =
        "DELETE FROM bc_vendor WHERE company_id = @CompanyId AND id = @Id AND updated_at = @ExpectedUpdatedAt";

    // MM-BR-857. Purchase prices are kept per price group: they block only when no other vendor of the company uses the group.
    // Documents and prices of the company's vendor belong to the company
    private const string SelectInUse = """
        SELECT EXISTS (SELECT 1 FROM mm_purchase_order WHERE vendor_id = v.id)
            OR EXISTS (SELECT 1 FROM mm_goods_receipt WHERE vendor_id = v.id)
            OR EXISTS (SELECT 1 FROM mm_ap_payment WHERE vendor_id = v.id)
            OR (EXISTS (SELECT 1 FROM bc_purchase_price p WHERE p.company_id = v.company_id AND p.vendor_price = v.vendor_price)
                AND NOT EXISTS (SELECT 1 FROM bc_vendor o
                                WHERE o.company_id = v.company_id AND o.vendor_price = v.vendor_price AND o.id <> v.id))
        FROM bc_vendor v
        WHERE v.company_id = @CompanyId AND v.id = @Id
        """;

    public async Task<VendorRow?> FindAsync(
        long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(CompanySql.Command(
            forUpdate ? SelectByIdForUpdate : SelectById, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToVendorRow();
    }

    public async Task<VendorRow?> FindAdjacentAsync(
        long id, bool forward, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<Row>(CompanySql.Command(
            forward ? SelectNext : SelectPrevious, companyId, new { Id = id }, transaction, cancellationToken));
        return row?.ToVendorRow();
    }

    public async Task<(IReadOnlyList<VendorRow> Items, int Total)> SearchAsync(
        VendorSearch search, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var parameters = new
        {
            NamePattern = string.IsNullOrWhiteSpace(search.VName) ? null : "%" + EscapeLike(search.VName.Trim()) + "%",
            ValidFlag = string.IsNullOrWhiteSpace(search.ValidFlag) ? null : search.ValidFlag.Trim(),
            search.Limit,
            search.Offset,
        };
        var rows = await transaction.Connection!.QueryAsync<Row>(
            CompanySql.Command(Search, companyId, parameters, transaction, cancellationToken));
        var total = await transaction.Connection!.ExecuteScalarAsync<int>(
            CompanySql.Command(Count, companyId, parameters, transaction, cancellationToken));
        return (rows.Select(r => r.ToVendorRow()).ToList(), total);
    }

    public Task<bool> NameExistsAsync(string vName, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectNameExists, companyId, new { VName = vName }, transaction, cancellationToken));

    public async Task<IReadOnlySet<string>> FindExistingNamesAsync(
        IReadOnlyCollection<string> vNames, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        if (vNames.Count == 0)
        {
            return new HashSet<string>();
        }
        return (await transaction.Connection!.QueryAsync<string>(CompanySql.Command(
            SelectExistingNames, companyId, new { VNames = vNames.ToArray() }, transaction, cancellationToken))).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<string>> FindNamesByBusinessRegNoAsync(
        string businessRegNo, long? exceptId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        (await transaction.Connection!.QueryAsync<string>(CompanySql.Command(
            SelectNamesByBusinessRegNo, companyId, new { BusinessRegNo = businessRegNo, ExceptId = exceptId }, transaction,
            cancellationToken))).ToList();

    public Task<long> InsertAsync(
        Vendor vendor, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<long>(
            CompanySql.Command(Insert, companyId, Parameters(vendor, createdBy, null), transaction, cancellationToken));

    public async Task<bool> UpdateAsync(
        Vendor vendor, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction,
        CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update, companyId, Parameters(vendor, updatedBy, expectedUpdatedAt), transaction, cancellationToken)) == 1;

    public Task<bool> IsInUseAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectInUse, companyId, new { Id = id }, transaction, cancellationToken));

    public async Task<bool> DeleteAsync(
        long id, DateTimeOffset expectedUpdatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Delete,
            companyId,
            // Npgsql only accepts UTC values for timestamptz parameters
            new { Id = id, ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime },
            transaction,
            cancellationToken)) == 1;

    private static string EscapeLike(string value) => value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static DynamicParameters Parameters(Vendor vendor, string userId, DateTimeOffset? expectedUpdatedAt)
    {
        var f = vendor.Fields;
        var parameters = new DynamicParameters(new
        {
            vendor.Id,
            vendor.VName,
            f.Contact,
            f.Contact2,
            f.Phone1,
            f.Phone2,
            f.Phone3,
            f.FaxNo,
            f.Email,
            f.Terms,
            f.ValidFlag,
            f.Remarks,
            f.Addr1,
            f.Addr2,
            f.City,
            f.State,
            f.Country,
            f.ZipCode,
            f.ShipAddr1,
            f.ShipAddr2,
            f.ShipCity,
            f.ShipState,
            f.ShipCountry,
            f.ShipZipCode,
            f.VendorPrice,
            f.CurrencyCode,
            f.TaxCodeId,
            f.TaxPartyType,
            f.BusinessRegNo,
            f.CeoName,
            f.BusinessType,
            f.BusinessItem,
            f.TaxIncluded,
            UserId = userId,
        });
        if (expectedUpdatedAt is { } expected)
        {
            parameters.Add("ExpectedUpdatedAt", expected.UtcDateTime);
        }
        return parameters;
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record Row(
        long Id,
        string VName,
        string? Contact,
        string? Contact2,
        string? Phone1,
        string? Phone2,
        string? Phone3,
        string? FaxNo,
        string? Email,
        string? Terms,
        string? ValidFlag,
        string? Remarks,
        string? Addr1,
        string? Addr2,
        string? City,
        string? State,
        string? Country,
        string? ZipCode,
        string? ShipAddr1,
        string? ShipAddr2,
        string? ShipCity,
        string? ShipState,
        string? ShipCountry,
        string? ShipZipCode,
        string? VendorPrice,
        string? CurrencyCode,
        long? TaxCodeId,
        string? TaxPartyType,
        string? BusinessRegNo,
        string? CeoName,
        string? BusinessType,
        string? BusinessItem,
        DateTime CreatedAt,
        string CreatedBy,
        DateTime UpdatedAt,
        string UpdatedBy,
        decimal BalAmt,
        string? TaxCode,
        bool? TaxIncluded)
    {
        public VendorRow ToVendorRow() => new(
            Id,
            VName,
            new VendorFields(
                Contact, Contact2, Phone1, Phone2, Phone3, FaxNo, Email, Terms, ValidFlag, Remarks, Addr1, Addr2, City, State, Country,
                ZipCode, ShipAddr1, ShipAddr2, ShipCity, ShipState, ShipCountry, ShipZipCode, VendorPrice, CurrencyCode, TaxCodeId,
                TaxPartyType, BusinessRegNo, CeoName, BusinessType, BusinessItem, TaxIncluded),
            BalAmt,
            TaxCode,
            Utc(CreatedAt),
            CreatedBy,
            Utc(UpdatedAt),
            UpdatedBy);

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
