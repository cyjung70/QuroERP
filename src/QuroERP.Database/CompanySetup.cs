using System.Text.RegularExpressions;
using Npgsql;

namespace QuroERP.Database;

/// <summary>
/// Sets the country of one company at installation (BC-BR-313), named by its company code (BC-BR-301): country, base currency,
/// default language, time zone (BC-BR-318), the module quantity decimals and rounding mode and the default tax codes (BC-BR-505)
/// all come from the country profile (US = USD/en/America/New_York, KR = KRW/ko/Asia/Seoul). The time zone can be given instead
/// of the default. Unit price decimals (bc_country_decimal) are rows for every country and do not change with the company country.
/// A company code that does not exist makes a new company with its basic data (TASK-CORE-090); other companies are not touched.
/// Blocked once the company has any document, stock movement or exchange rate.
/// </summary>
public static partial class CompanySetup
{
    public const string AuditUser = "system";

    /// <summary>Country defaults. The Database tool references no other project (layers.md), so these copy
    /// ICountryProfile (UsCountryProfile, KrCountryProfile); a test keeps them equal.</summary>
    public static IReadOnlyDictionary<string, CountryDefaults> Countries { get; } = new Dictionary<string, CountryDefaults>
    {
        ["US"] = new("US", "USD", "en", "America/New_York", "MM/dd/yyyy", [new("MM", 2, "HALF_UP"), new("SD", 0, "HALF_UP")]),
        ["KR"] = new("KR", "KRW", "ko", "Asia/Seoul", "yyyy-MM-dd", [new("MM", 2, "HALF_UP"), new("SD", 0, "HALF_UP")]),
    };

    /// <summary>BC-BR-301: company code missing or not 1~10 upper-case letters, digits, '-' or '_'.</summary>
    public const string InvalidCompanyCode = "BC-E-301";

    public const int CompanyCodeMaxLength = 10;

    // Rows of the company that mean it has started trading (BC-BR-312, BC-BR-313). A new installation has rows without a company
    // until the first company takes them over, so a new company (@id NULL) looks at those
    private const string HasTransactions = """
        SELECT EXISTS (SELECT 1 FROM mm_purchase_order WHERE company_id IS NOT DISTINCT FROM @id)
            OR EXISTS (SELECT 1 FROM mm_goods_movement WHERE company_id IS NOT DISTINCT FROM @id)
            OR EXISTS (SELECT 1 FROM mm_ap_payment WHERE company_id IS NOT DISTINCT FROM @id)
            OR EXISTS (SELECT 1 FROM sd_sales_order WHERE company_id IS NOT DISTINCT FROM @id)
            OR EXISTS (SELECT 1 FROM sd_sales_invoice WHERE company_id IS NOT DISTINCT FROM @id)
            OR EXISTS (SELECT 1 FROM sd_ar_receipt WHERE company_id IS NOT DISTINCT FROM @id)
            OR EXISTS (SELECT 1 FROM bc_exchange_rate WHERE company_id IS NOT DISTINCT FROM @id)
        """;

    // Company setups wait for each other, so two new companies cannot both become the first one
    private const string LockCompanies = "SELECT pg_advisory_xact_lock(hashtext('bc_company'))";

    private const string FindCompany = "SELECT id FROM bc_company WHERE company_code = @company_code FOR UPDATE";

    private const string HasCompany = "SELECT EXISTS (SELECT 1 FROM bc_company)";

    private const string MissingMasterValue = """
        SELECT NOT EXISTS (SELECT 1 FROM bc_currency WHERE currency_code = @currency_code AND use_yn)
            OR NOT EXISTS (SELECT 1 FROM sys_language WHERE lang_code = @lang_code AND use_yn)
        """;

    private const string InsertCompany = """
        INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, date_format,
                                created_by, updated_by)
        VALUES (@company_code, @name, @country_code, @currency_code, @lang_code, @time_zone, @date_format, @audit_user, @audit_user)
        RETURNING id
        """;

    // Tables with the company key (TASK-CORE-087). Rows written before the first company existed (Seed and Demo of a new
    // installation) have none; the first company takes them over, and then company_id becomes NOT NULL (TASK-CORE-104)
    private const string CompanyKeyTables = """
        SELECT c.table_name FROM information_schema.columns c
        JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
        WHERE c.table_schema = current_schema() AND c.column_name = 'company_id'
        ORDER BY c.table_name
        """;

    // Seed 0745 (TASK-CORE-104): company_id NOT NULL once the first company owns every row. A database before it keeps the
    // transition default, and company_id stays NULL-able there
    private const string HasEnforceCompanyKey = "SELECT to_regproc('sys_enforce_company_key') IS NOT NULL";

    private const string EnforceCompanyKey = "SELECT sys_enforce_company_key()";

    private const string UpdateCompany = """
        UPDATE bc_company
        SET name = coalesce(@name, name), country_code = @country_code, base_currency_code = @currency_code,
            default_lang_code = @lang_code, time_zone = @time_zone,
            -- BC-BR-438: a new country brings its date format; the same country keeps the one the localization setting chose
            date_format = CASE WHEN country_code <> @country_code THEN @date_format ELSE date_format END,
            updated_at = now(), updated_by = @audit_user
        WHERE id = @id
        """;

    // A new installation has the default business place from the schema script with its code as the name (BC-BR-319); it has
    // no company yet until the first company takes it over below. Default business places are per company (TASK-CORE-094)
    private const string NameDefaultBusinessPlace = """
        UPDATE bc_business_place
        SET business_place_name = @name, updated_at = now(), updated_by = @audit_user
        WHERE company_id IS NULL AND is_default
        """;

    // A company other than the first gets the first company's basic data (0431); the first one took over the installation rows
    private const string CreateBasicData = "SELECT sys_create_company_basic_data(@id)";

    // BC-BR-505: the country's default tax codes; codes of an earlier country stay
    private const string AddCountryTaxCodes = "SELECT sys_add_country_tax_codes(@id, @country_code)";

    // Module decimals are per company (TASK-CORE-094)
    private const string UpsertDecimalSetting = """
        INSERT INTO sys_decimal_setting (company_id, module, qty_decimals, rounding_mode, created_by, updated_by)
        VALUES (@id, @module, @qty_decimals, @rounding_mode, @audit_user, @audit_user)
        ON CONFLICT (company_id, module) DO UPDATE
           SET qty_decimals = EXCLUDED.qty_decimals,
               rounding_mode = EXCLUDED.rounding_mode,
               updated_at = now(),
               updated_by = EXCLUDED.updated_by
        """;

    /// <param name="companyCode">The company (BC-BR-301); trimmed and upper-cased.</param>
    /// <param name="companyName">Required when the company does not exist yet; otherwise the name changes only when given.</param>
    /// <param name="timeZone">IANA time zone instead of the country default (BC-BR-318).</param>
    /// <returns>true when the company was created, false when the existing company was updated.</returns>
    /// <exception cref="ArgumentException">A country other than US or KR (BC-E-313), an unknown time zone (BC-E-318) or a bad company
    /// code (BC-E-301).</exception>
    /// <exception cref="InvalidOperationException">The company has transactions, the name is missing, or the currency or language is
    /// not in use.</exception>
    public static async Task<bool> SetCountryAsync(
        string connectionString, string countryCode, string companyCode, string? companyName, string? timeZone,
        CancellationToken cancellationToken)
    {
        var profile = Countries.GetValueOrDefault(countryCode)
            ?? throw new ArgumentException($"BC-E-313: {countryCode}", nameof(countryCode));
        var code = NormalizeCompanyCode(companyCode)
            ?? throw new ArgumentException($"{InvalidCompanyCode}: {companyCode}", nameof(companyCode));
        var zone = string.IsNullOrWhiteSpace(timeZone) ? profile.DefaultTimeZone : timeZone.Trim();
        if (!IsKnownTimeZone(zone))
        {
            throw new ArgumentException($"BC-E-318: {zone}", nameof(timeZone));
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await ExecuteAsync(connection, transaction, LockCompanies, cancellationToken);
        var companyId = await ScalarAsync(connection, transaction, FindCompany, cancellationToken, ("company_code", code)) as long?;
        var first = companyId is null && await ScalarAsync(connection, transaction, HasCompany, cancellationToken) is false;
        if ((companyId is not null || first)
            && await ScalarAsync(connection, transaction, HasTransactions, cancellationToken, ("id", companyId)) is true)
        {
            throw new InvalidOperationException($"회사 {code}에 거래(문서·재고 이동·환율)가 있어 국가를 바꿀 수 없습니다 (BC-BR-313).");
        }
        if (companyId is null && string.IsNullOrWhiteSpace(companyName))
        {
            throw new InvalidOperationException($"회사 {code}가 없습니다. --company-name으로 회사 이름을 함께 입력하세요.");
        }
        if (await ScalarAsync(connection, transaction, MissingMasterValue, cancellationToken,
                ("currency_code", profile.BaseCurrencyCode), ("lang_code", profile.DefaultLangCode)) is true)
        {
            throw new InvalidOperationException(
                $"통화 {profile.BaseCurrencyCode} 또는 언어 {profile.DefaultLangCode}가 사용 중이 아닙니다. 먼저 마이그레이션(Schema)을 적용하세요.");
        }

        var name = string.IsNullOrWhiteSpace(companyName) ? null : companyName.Trim();
        (string, object?)[] company =
        [
            ("company_code", code), ("name", name), ("country_code", profile.CountryCode), ("currency_code", profile.BaseCurrencyCode),
            ("lang_code", profile.DefaultLangCode), ("time_zone", zone), ("date_format", profile.DateFormat), ("audit_user", AuditUser), ("id", companyId),
        ];
        var created = companyId is null;
        if (created)
        {
            companyId = (long)(await ScalarAsync(connection, transaction, InsertCompany, cancellationToken, company))!;
        }
        else
        {
            await ExecuteAsync(connection, transaction, UpdateCompany, cancellationToken, company);
        }

        if (first)
        {
            await ExecuteAsync(connection, transaction, NameDefaultBusinessPlace, cancellationToken, ("name", name), ("audit_user", AuditUser));
            await AdoptRowsWithoutCompanyAsync(connection, transaction, cancellationToken);
        }
        else if (created)
        {
            await ExecuteAsync(connection, transaction, CreateBasicData, cancellationToken, ("id", companyId));
        }

        await ExecuteAsync(connection, transaction, AddCountryTaxCodes, cancellationToken,
            ("id", companyId), ("country_code", profile.CountryCode));
        foreach (var setting in profile.DecimalSettings)
        {
            await ExecuteAsync(connection, transaction, UpsertDecimalSetting, cancellationToken,
                ("id", companyId), ("module", setting.Module), ("qty_decimals", setting.QtyDecimals),
                ("rounding_mode", setting.RoundingMode), ("audit_user", AuditUser));
        }

        await transaction.CommitAsync(cancellationToken);
        return created;
    }

    /// <summary>BC-BR-301: trimmed and upper-cased; null when empty, longer than 10 or not letters, digits, '-' or '_'.</summary>
    public static string? NormalizeCompanyCode(string? companyCode)
    {
        var code = companyCode?.Trim().ToUpperInvariant();
        return code is { Length: > 0 and <= CompanyCodeMaxLength } && CompanyCodePattern().IsMatch(code) ? code : null;
    }

    /// <summary>Same check as CompanyRules.IsKnownTimeZone: an IANA name the system knows, not a Windows name.</summary>
    public static bool IsKnownTimeZone(string timeZone) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var zone) && zone.HasIanaId;

    /// <summary>Gives every row without a company to the company just created (the first one). After the transition default is
    /// gone (Seed 0745), company_id becomes NOT NULL, so a later INSERT without a company fails (database.md "회사 키").</summary>
    private static async Task AdoptRowsWithoutCompanyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        var tables = new List<string>();
        await using (var command = Command(connection, transaction, CompanyKeyTables, []))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(reader.GetString(0));
            }
        }
        foreach (var table in tables)
        {
            // Table names come from the catalog, not from input
            await ExecuteAsync(connection, transaction,
                $"UPDATE {table} SET company_id = (SELECT min(id) FROM bc_company) WHERE company_id IS NULL", cancellationToken);
        }
        if (await ScalarAsync(connection, transaction, HasEnforceCompanyKey, cancellationToken) is true)
        {
            await ExecuteAsync(connection, transaction, EnforceCompanyKey, cancellationToken);
        }
    }

    private static async Task<object?> ScalarAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [GeneratedRegex("^[A-Z0-9_-]+$")]
    private static partial Regex CompanyCodePattern();

    private static NpgsqlCommand Command(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, (string Name, object? Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            // Typed parameters: @name may be NULL, which Npgsql cannot infer a type for
            command.Parameters.Add(new NpgsqlParameter(name, value ?? DBNull.Value)
            {
                NpgsqlDbType = value is int ? NpgsqlTypes.NpgsqlDbType.Integer
                    : name == "id" ? NpgsqlTypes.NpgsqlDbType.Bigint
                    : NpgsqlTypes.NpgsqlDbType.Varchar,
            });
        }
        return command;
    }
}

/// <summary>Installation defaults of one country (bc_company and sys_decimal_setting values).</summary>
public sealed record CountryDefaults(
    string CountryCode, string BaseCurrencyCode, string DefaultLangCode, string DefaultTimeZone, string DateFormat,
    IReadOnlyList<DecimalDefaults> DecimalSettings);

/// <summary>One sys_decimal_setting row.</summary>
public sealed record DecimalDefaults(string Module, int QtyDecimals, string RoundingMode);
