using System.Data;
using Dapper;
using QuroErp.Application.Bc.Companies;
using QuroErp.Contracts.Bc.Companies;
using QuroErp.Domain.Bc.Companies;
using QuroErp.Infrastructure.Common.Persistence;

namespace QuroErp.Infrastructure.Bc.Companies;

internal sealed class CompanyRepository : ICompanyRepository
{
    // The signed-in company (TASK-CORE-094): one row of bc_company, its code read only
    private const string Select = """
        SELECT company_code, name, billto, shipto, contact, tel_no, fax_no, represent, email,
               country_code, base_currency_code, default_lang_code, time_zone, billing_mode, logo_image IS NOT NULL AS has_logo,
               created_at, created_by, updated_at, updated_by
        FROM bc_company
        WHERE id = @CompanyId
        """;

    private const string Lock = Select + " FOR UPDATE";

    private const string Update = """
        UPDATE bc_company
        SET name = @Name, billto = @Billto, shipto = @Shipto, contact = @Contact, tel_no = @TelNo, fax_no = @FaxNo,
            represent = @Represent, email = @Email,
            country_code = @CountryCode, base_currency_code = @BaseCurrencyCode, default_lang_code = @DefaultLangCode,
            time_zone = @TimeZone, billing_mode = @BillingMode, updated_at = now(), updated_by = @UpdatedBy
        WHERE id = @CompanyId AND updated_at = @ExpectedUpdatedAt
        """;

    // The same tables as QuroERP.Database CompanySetup, which blocks the installation country change (BC-BR-312, BC-BR-313).
    // Only the company's own transactions lock its country and base currency (TASK-CORE-094)
    private const string SelectHasTransactions = """
        SELECT EXISTS (SELECT 1 FROM mm_purchase_order WHERE company_id = @CompanyId)
            OR EXISTS (SELECT 1 FROM mm_goods_movement WHERE company_id = @CompanyId)
            OR EXISTS (SELECT 1 FROM mm_ap_payment WHERE company_id = @CompanyId)
            OR EXISTS (SELECT 1 FROM sd_sales_order WHERE company_id = @CompanyId)
            OR EXISTS (SELECT 1 FROM sd_sales_invoice WHERE company_id = @CompanyId)
            OR EXISTS (SELECT 1 FROM sd_ar_receipt WHERE company_id = @CompanyId)
            OR EXISTS (SELECT 1 FROM bc_exchange_rate WHERE company_id = @CompanyId)
        """;

    private const string SelectHasUnbilledShipments = """
        SELECT EXISTS (
            SELECT 1
            FROM sd_shipment_line l
            JOIN sd_shipment s ON s.id = l.shipment_id AND s.company_id = @CompanyId
            WHERE l.company_id = @CompanyId AND s.status <> @VoidStatus AND l.ship_qty > l.billed_qty + l.returned_unbilled_qty)
        """;

    private const string SelectLogo = """
        SELECT logo_image, logo_content_type
        FROM bc_company
        WHERE logo_image IS NOT NULL
          AND id = @CompanyId
        """;

    private const string UpdateLogo = """
        UPDATE bc_company
        SET logo_image = @Image, logo_content_type = @ContentType, updated_at = now(), updated_by = @UpdatedBy
        WHERE id = @CompanyId
        """;

    private const string VoidShipmentStatus = "VO";

    public async Task<CompanyDto?> FindAsync(bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var row = await transaction.Connection!.QuerySingleOrDefaultAsync<CompanyRow>(
            CompanySql.Command(forUpdate ? Lock : Select, companyId, null, transaction, cancellationToken));
        return row?.ToDto();
    }

    public async Task<bool> UpdateAsync(
        CompanyFields fields, DateTimeOffset expectedUpdatedAt, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            Update,
            companyId,
            new
            {
                fields.Name,
                fields.Billto,
                fields.Shipto,
                fields.Contact,
                fields.TelNo,
                fields.FaxNo,
                fields.Represent,
                fields.Email,
                fields.CountryCode,
                fields.BaseCurrencyCode,
                fields.DefaultLangCode,
                fields.TimeZone,
                fields.BillingMode,
                UpdatedBy = updatedBy,
                ExpectedUpdatedAt = expectedUpdatedAt.UtcDateTime,
            },
            transaction,
            cancellationToken)) == 1;

    public Task<bool> HasTransactionsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(
            CompanySql.Command(SelectHasTransactions, companyId, null, transaction, cancellationToken));

    public Task<bool> HasUnbilledShipmentsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.ExecuteScalarAsync<bool>(CompanySql.Command(
            SelectHasUnbilledShipments, companyId, new { VoidStatus = VoidShipmentStatus }, transaction, cancellationToken));

    public Task<CompanyLogoRow?> FindLogoAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleOrDefaultAsync<CompanyLogoRow>(
            CompanySql.Command(SelectLogo, companyId, null, transaction, cancellationToken));

    public async Task<bool> UpdateLogoAsync(
        byte[] image, string contentType, string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var affected = await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateLogo, companyId, new { Image = image, ContentType = contentType, UpdatedBy = updatedBy }, transaction, cancellationToken));
        return affected > 0;
    }

    public async Task<bool> DeleteLogoAsync(string updatedBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var affected = await transaction.Connection!.ExecuteAsync(CompanySql.Command(
            UpdateLogo, companyId, new { Image = (byte[]?)null, ContentType = (string?)null, UpdatedBy = updatedBy }, transaction, cancellationToken));
        return affected > 0;
    }

    // Npgsql reads timestamptz as a UTC DateTime; Dapper does not convert it to DateTimeOffset for constructor binding
    private sealed record CompanyRow(
        string CompanyCode, string Name, string? Billto, string? Shipto, string? Contact, string? TelNo, string? FaxNo, string? Represent, string? Email,
        string CountryCode, string BaseCurrencyCode, string DefaultLangCode,
        string TimeZone, string BillingMode, bool HasLogo, DateTime CreatedAt, string CreatedBy, DateTime UpdatedAt, string UpdatedBy)
    {
        public CompanyDto ToDto() => new(
            Name, Billto, Shipto, Contact, TelNo, FaxNo, Represent, Email, CountryCode, BaseCurrencyCode,
            DefaultLangCode, TimeZone, BillingMode, HasLogo, Utc(CreatedAt), CreatedBy, Utc(UpdatedAt), UpdatedBy)
        {
            CompanyCode = CompanyCode,
        };

        private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
