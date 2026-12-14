using System.Text;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Companies;
using QuroErp.Application.Bc.FieldPolicies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Sd.Customers;

/// <summary>
/// CustomerUploadService with the Dapper repository on real PostgreSQL (SD-UC-048). Shares the customer schema: without a company
/// the country is US, so every row names the NONE tax code. The sales rep KIM is added to SALES_REP.
/// </summary>
[Collection(CustomerSchemaDefinition.Name)]
public class CustomerUploadServiceTests : IAsyncLifetime
{
    private const string Header = "cName,shipName,phone1,rep,zipCode,addr1,state,taxCode";
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly AuthSchemaFixture _db;

    public CustomerUploadServiceTests(AuthSchemaFixture db) => _db = db;

    private CustomerUploadService Service => new(
        _db.Get<ICustomerRepository>(), _db.Get<ICompanyRepository>(), _db.Get<ILocalizationRepository>(), _db.Get<ITaxCodeRepository>(),
        _db.Get<ICodeRepository>(), new FixedClock(), _db.Get<IUnitOfWorkFactory>(), _db.Company);

    private CustomerService Customers => new(
        _db.Get<ICustomerRepository>(), _db.Get<ICompanyRepository>(), _db.Get<ILocalizationRepository>(), _db.Get<ITaxCodeRepository>(),
        new CodeValidator(_db.Get<ICodeRepository>(), _db.Get<IUnitOfWorkFactory>(), _db.Company), new FixedClock(),
        _db.Get<IUnitOfWorkFactory>(), _db.Company,
        new FieldPolicyService(
            _db.Get<IFieldPolicyRepository>(), _db.Get<ICountryPackProvider>(), _db.Get<ILocalizationRepository>(), _db.Get<IUnitOfWorkFactory>(),
            _db.Company));

    public Task InitializeAsync() =>
        ExecuteAsync(
            """
            INSERT INTO sys_code_minor (major_id, minor_code, sort_order, created_by, updated_by)
            SELECT m.id, 'KIM', 10, 't', 't' FROM sys_code_major m
            WHERE m.major_code = 'SALES_REP' AND NOT EXISTS (
                SELECT 1 FROM sys_code_minor n WHERE n.major_id = m.id AND n.minor_code = 'KIM')
            """);

    public Task DisposeAsync() => Task.CompletedTask;

    [DatabaseFact, Trait("Id", "SD-UC-048-T04"), Trait("Id", "SD-UT-316"), Trait("Id", "SD-UT-317")]
    public async Task AGoodFile_IsCheckedThenSaved_WithTheDefaultsOfTheScreen()
    {
        var (first, second) = (NewName(), NewName());
        var file = File(
            Row(first.ToLowerInvariant(), "ship to"),
            Row(second, "other", extra: "\"2 Elm St, Unit 5\""));

        var check = await Service.ValidateAsync(file, None);
        var saved = await Service.SaveAsync(file, "kim", None);

        check.Should().BeEquivalentTo(new CustomerUploadCheckDto(2, []));
        saved.CreatedCount.Should().Be(2);
        var found = await FindAsync(first);
        (found.CName, found.ShipName, found.Terms, found.ValidFlag, found.PriceLevel, found.ShipZipCode, found.TaxCode, found.CreatedBy)
            .Should().Be((first, "SHIP TO", "COD_CHECK", "Y", first, "90001", "NONE", "kim"));
        (found.BillingFlow, found.StartDt, found.CreditLimit).Should().Be(("SHIP_AND_BILL", (DateOnly?)FixedClock.Day, (decimal?)0m));
        (await FindAsync(second)).Addr1.Should().Be("2 Elm St, Unit 5");
    }

    [DatabaseFact, Trait("Id", "SD-UC-048-T02"), Trait("Id", "SD-UT-317"), Trait("Id", "SD-UT-314")]
    public async Task OneWrongRow_ListsItsColumnAndValue_AndSavesNothing()
    {
        var (good, bad) = (NewName(), NewName());
        var file = File(Row(good, "ship to"), Row(bad, "ship to", phone: new string('9', 31)));

        var check = await Service.ValidateAsync(file, None);
        var save = () => Service.SaveAsync(file, "kim", None);

        check.RowCount.Should().Be(2);
        var error = check.Errors.Should().ContainSingle().Which;
        (error.Row, error.Column, error.Value, error.Reason).Should().Be((3, "phone1", new string('9', 31), Customer.InvalidTextCode));
        error.Args.Should().Equal("Phone1", "30");
        var refused = await save.Should().ThrowAsync<BadRequestException>();
        (refused.Which.Code, refused.Which.Args[0]).Should().Be((CustomerUploadFile.ErrorRowsCode, (object)1));
        (await SearchAsync(good)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "SD-UC-048-T03"), Trait("Id", "SD-UT-316")]
    public async Task NamesAlreadyUsed_OrTwiceInTheFile_AreWrongRows()
    {
        var existing = NewName();
        await Service.SaveAsync(File(Row(existing, "ship to")), "kim", None);
        var twice = NewName();

        var check = await Service.ValidateAsync(
            File(Row(existing.ToLowerInvariant(), "ship to"), Row(twice, "a"), Row(" " + twice + " ", "b")), None);

        check.Errors.Select(e => (e.Row, e.Column, e.Reason, e.Args.Single())).Should().Equal(
            (2, "cName", Customer.DuplicateNameCode, existing), (4, "cName", Customer.DuplicateNameCode, twice));
    }

    [DatabaseFact, Trait("Id", "SD-UT-316"), Trait("Id", "SD-UT-334")]
    public async Task UnknownCodesCurrenciesAndTaxCodes_AndMissingValues_AreWrongRows()
    {
        var file = FileWith(
            "cName,shipName,phone1,rep,zipCode,terms,currencyCode,taxCode",
            $"{NewName()},s,1,NOBODY,90001,NET_999,XYZ,NOPE",
            $"{NewName()},,1,KIM,90001,,,NONE",
            $"{NewName()},s,1,KIM,90001,,,");

        var check = await Service.ValidateAsync(file, None);

        check.Errors.Select(e => (e.Row, e.Column, e.Reason)).Should().Equal(
            (2, "rep", CodeMessages.InvalidCode),
            (2, "terms", CodeMessages.InvalidCode),
            (2, "currencyCode", Customer.CurrencyCode),
            (2, "taxCode", Customer.TaxCodeCode),
            (3, "shipName", Customer.RequiredCode),
            (4, "taxCode", Customer.UsTaxCodeRequiredCode));
        check.Errors[0].Args.Should().Equal("SALES_REP", "NOBODY");
    }

    [DatabaseFact, Trait("Id", "SD-UC-048-T01"), Trait("Id", "SD-UT-315")]
    public async Task AFileWithoutARequiredColumn_IsRefusedWithoutCheckingRows()
    {
        var file = Encoding.UTF8.GetBytes("cName,phone1,rep\nACME,1,KIM\n");

        var act = () => Service.ValidateAsync(file, None);

        var refused = await act.Should().ThrowAsync<DomainException>();
        refused.Which.Args.Should().Equal(CustomerUploadFile.MissingColumnProblem, "zipCode");
        refused.Which.Code.Should().Be(CustomerUploadFile.FileCode);
    }

    private static string NewName() => "UPL " + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static string Row(string name, string shipName, string phone = "555-0100", string extra = "1 Main St") =>
        $"{name},{shipName},{phone},KIM,90001,{extra},CA,NONE";

    private static byte[] File(params string[] rows) => FileWith(Header, rows);

    private static byte[] FileWith(string header, params string[] rows) =>
        Encoding.UTF8.GetBytes(header + "\r\n" + string.Join("\r\n", rows) + "\r\n");

    private async Task<CustomerDto> FindAsync(string name) => (await SearchAsync(name)).Single();

    private async Task<IReadOnlyList<CustomerDto>> SearchAsync(string name) =>
        (await Customers.SearchAsync(new CustomerSearchQuery { CName = name }, None)).Items;

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_db.ConnectionString);
        await connection.ExecuteAsync(sql);
    }

    private sealed class FixedClock : IBusinessClock
    {
        public static readonly DateOnly Day = new(2026, 12, 10);

        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => Day;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }
}
