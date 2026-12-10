using FluentAssertions;
using Npgsql;

namespace QuroERP.Database.Tests;

/// <summary>
/// Default tax codes of --set-country (TASK-CORE-017, BC-BR-505) and the country values the Seed holds whatever the company
/// country (BC-BR-422, BC-BR-428). Its own migrated schema, which starts without a company.
/// </summary>
public class CompanySetupTaxCodeTests : IClassFixture<MigratedSchemaFixture>
{
    private readonly MigratedSchemaFixture _db;

    public CompanySetupTaxCodeTests(MigratedSchemaFixture db) => _db = db;

    [DatabaseFact, Trait("Id", "CORE-017-IT-01"), Trait("Rule", "BC-BR-505")]
    public async Task SetCountry_KrThenUs_AddsCountryTaxCodesAndKeepsExistingOnes()
    {
        // Before the first company, unit price decimals of every country and the currency countries are already there
        CountryDecimals().Should().Equal(("KR", "MM", 2), ("KR", "SD", 0), ("US", "MM", 4), ("US", "SD", 2));
        CurrencyCountries().Should().Contain(("KRW", "KR")).And.Contain(("USD", "US"));

        await CompanySetup.SetCountryAsync(_db.ConnectionString, "KR", "MAIN", "Quro Korea", null, CancellationToken.None);

        TaxCodes().Should().Equal(
            ("NONE", "NONE", 0m, true), ("VAT0", "VAT_ZERO", 0m, true), ("VAT10", "VAT_STANDARD", 10m, true),
            ("VATEX", "VAT_EXEMPT", 0m, true));
        TaxCodeNames("VAT10").Should().Equal(("en", "VAT 10%"), ("ko", "과세 10%"));

        // A code the company changed stays as it is when the setup runs again
        Execute("""
            UPDATE bc_tax_code SET use_yn = false WHERE tax_code = 'VAT0';
            UPDATE bc_tax_code_translation SET name = 'Zero rate' WHERE lang_code = 'en'
                AND tax_code_id = (SELECT id FROM bc_tax_code WHERE tax_code = 'VAT0');
            """);
        await CompanySetup.SetCountryAsync(_db.ConnectionString, "KR", "MAIN", null, null, CancellationToken.None);

        TaxCodes().Should().Contain(("VAT0", "VAT_ZERO", 0m, false)).And.HaveCount(4);
        TaxCodeNames("VAT0").Should().Contain(("en", "Zero rate"));

        // A country change adds the new country's codes and keeps the old ones
        await CompanySetup.SetCountryAsync(_db.ConnectionString, "US", "MAIN", null, null, CancellationToken.None);

        TaxCodes().Should().Equal(
            ("EXEMPT", "SALES_TAX_EXEMPT", 0m, true), ("NONE", "NONE", 0m, true), ("VAT0", "VAT_ZERO", 0m, false),
            ("VAT10", "VAT_STANDARD", 10m, true), ("VATEX", "VAT_EXEMPT", 0m, true));
        TaxCodeNames("EXEMPT").Should().Equal(("en", "Tax exempt"), ("ko", "면세"));

        // The company country does not change the country rows
        CountryDecimals().Should().Equal(("KR", "MM", 2), ("KR", "SD", 0), ("US", "MM", 4), ("US", "SD", 2));
        CurrencyCountries().Should().Contain(("KRW", "KR")).And.Contain(("USD", "US"));
    }

    private void Execute(string sql)
    {
        using var connection = _db.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    private List<(string, string, decimal, bool)> TaxCodes() => Rows(
        "SELECT tax_code, tax_kind, rate, use_yn FROM bc_tax_code ORDER BY tax_code",
        r => (r.GetString(0), r.GetString(1), r.GetDecimal(2), r.GetBoolean(3)));

    private List<(string, string)> TaxCodeNames(string taxCode) => Rows(
        """
        SELECT n.lang_code, n.name FROM bc_tax_code_translation n JOIN bc_tax_code t ON t.id = n.tax_code_id
        WHERE t.tax_code = @tax_code ORDER BY n.lang_code
        """,
        r => (r.GetString(0), r.GetString(1)), ("tax_code", taxCode));

    private List<(string, string, int)> CountryDecimals() => Rows(
        "SELECT country_code, module, unit_price_decimals FROM bc_country_decimal ORDER BY country_code, module",
        r => (r.GetString(0), r.GetString(1), r.GetInt32(2)));

    private List<(string, string)> CurrencyCountries() => Rows(
        "SELECT currency_code, country_code FROM bc_currency WHERE country_code IS NOT NULL ORDER BY currency_code",
        r => (r.GetString(0), r.GetString(1)));

    private List<T> Rows<T>(string sql, Func<NpgsqlDataReader, T> read, params (string Name, object Value)[] parameters)
    {
        using var connection = _db.Open();
        using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
        {
            rows.Add(read(reader));
        }
        return rows;
    }
}
