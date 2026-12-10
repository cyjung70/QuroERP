using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DbUp.Engine.Output;
using FluentAssertions;
using Npgsql;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common.Auth;
using QuroERP.Database;
using QuroErp.Domain.Bc.Localization;
using QuroErp.Infrastructure.Tests.Common.Isolation;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Common.Installation;

/// <summary>
/// An empty database installed in the order of database.md (migration → --set-country → --create-admin) for US and for KR
/// (TASK-CORE-017, BC-BR-313, BC-BR-505): the signed-in admin reads the country's values from GET /api/bc/localization and the
/// country's default tax codes from GET /api/bc/tax-codes. Each case has its own schema.
/// </summary>
public sealed class InstallationApiTests
{
    private const string CompanyCode = "MAIN";
    private const string AdminUserId = "install_admin";
    private const string Password = "Install-Pass-1";

    public static TheoryData<string, string[]> Countries() => new()
    {
        { "US", ["EXEMPT", "NONE"] },
        { "KR", ["NONE", "VAT0", "VAT10", "VATEX"] },
    };

    [DatabaseTheory, Trait("Id", "CORE-017-IT-02"), Trait("Rule", "BC-BR-313"), Trait("Rule", "BC-BR-505")]
    [MemberData(nameof(Countries))]
    public async Task EmptyDatabase_InstalledForCountry_ReturnsCountryLocalizationAndDefaultTaxCodes(string country, string[] taxCodes)
    {
        using var schema = new EmptySchema();

        var migration = DatabaseMigrator.Upgrade(schema.ConnectionString, includeDemo: false, schema.Name, new NoOpUpgradeLog());
        migration.Successful.Should().BeTrue(migration.ErrorScript?.Name);
        (await CompanySetup.SetCountryAsync(schema.ConnectionString, country, CompanyCode, $"Install {country}", null, CancellationToken.None))
            .Should().BeTrue();
        (await AdminAccount.CreateOrResetAsync(schema.ConnectionString, AdminUserId, Password, CompanyCode, CancellationToken.None))
            .Should().BeTrue();
        // The first sign-in would ask for a new password; the test skips that step
        schema.Execute($"UPDATE sys_app_user SET must_change_password = false, password_changed_at = now() WHERE userid = '{AdminUserId}'");

        using var factory = new RealDbApiFactory(schema.ConnectionString);
        using var client = await SignInAsync(factory);

        var profile = CountryProfiles.Get(country);
        var localization = (await client.GetFromJsonAsync<LocalizationDto>($"{LocalizationRoutes.Base}?lang=en"))!;
        localization.CountryCode.Should().Be(country);
        localization.BaseCurrencyCode.Should().Be(profile.BaseCurrencyCode);
        localization.DefaultLangCode.Should().Be(profile.DefaultLangCode);
        localization.TimeZone.Should().Be(profile.DefaultTimeZone);
        localization.TaxMethod.Should().Be(profile.TaxMethod);
        localization.DateFormat.Should().Be(profile.DateFormat);
        // BC-BR-422, BC-BR-428: every country's unit price decimals and the currency countries, whatever the company country
        localization.CountryDecimals.Should().Equal(
            new CountryDecimalDto("KR", "MM", 2), new CountryDecimalDto("KR", "SD", 0),
            new CountryDecimalDto("US", "MM", 4), new CountryDecimalDto("US", "SD", 2));
        localization.Currencies.Select(c => (c.CurrencyCode, c.CountryCode)).Should().Contain(("USD", "US")).And.Contain(("KRW", "KR"));
        localization.DecimalSettings.Should().Equal(
            profile.DefaultDecimalSettings.Select(s => new DecimalSettingDto(s.Module, s.QtyDecimals, Rounding.ToCode(s.RoundingMode))));

        var codes = (await client.GetFromJsonAsync<List<TaxCodeDto>>($"{TaxCodeRoutes.Base}?lang=en"))!;
        codes.Select(c => c.TaxCode).Should().Equal(taxCodes);
        codes.Should().OnlyContain(c => c.UseYn && c.Names.ContainsKey("en") && c.Names.ContainsKey("ko"));
    }

    private static async Task<HttpClient> SignInAsync(RealDbApiFactory factory)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(CompanyCode, AdminUserId, Password));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    /// <summary>A new empty schema (t_&lt;guid&gt;), dropped at the end.</summary>
    private sealed class EmptySchema : IDisposable
    {
        public EmptySchema()
        {
            Name = $"t_{Guid.NewGuid():N}";
            ConnectionString = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString) { SearchPath = Name }.ToString();
            Run(TestDatabase.ConnectionString!, $"CREATE SCHEMA {Name}");
        }

        public string Name { get; }

        public string ConnectionString { get; }

        public void Execute(string sql) => Run(ConnectionString, sql);

        public void Dispose() => Run(TestDatabase.ConnectionString!, $"DROP SCHEMA {Name} CASCADE");

        // The schema name is the t_<guid> this class made, and the SQL is fixed text of the test (not input)
        private static void Run(string connectionString, string sql)
        {
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = new NpgsqlCommand(sql, connection);
            command.ExecuteNonQuery();
        }
    }
}
