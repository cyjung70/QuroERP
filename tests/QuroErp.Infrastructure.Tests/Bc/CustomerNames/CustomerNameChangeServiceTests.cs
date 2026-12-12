using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.CustomerNames;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Sd.Customers;
using QuroErp.Contracts.Bc.CustomerNames;
using QuroErp.Domain.Common;
using QuroErp.Domain.Sd.Customers;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Sd.Customers;

namespace QuroErp.Infrastructure.Tests.Bc.CustomerNames;

/// <summary>
/// CustomerNameChangeService with the Dapper repository on real PostgreSQL (BC-UC-016, SD-BR-310~313). Each test makes its own
/// customers and documents in the signed-in company.
/// </summary>
[Collection(CustomerSchemaDefinition.Name)]
public class CustomerNameChangeServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private CustomerNameChangeService Service => new(db.Get<ICustomerRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company);

    [DatabaseFact, Trait("Id", "BC-UC-016-T01"), Trait("Id", "SD-UT-311"), Trait("Id", "SD-UT-302"), Trait("Id", "SD-UT-313")]
    public async Task ANewName_RenamesTheCustomer_AndItsDocumentsKeepTheCustomerId()
    {
        var oldName = NewName();
        var id = await CustomerAsync(oldName);
        var documents = await DocumentsAsync(id);
        var newName = NewName();

        var preview = await Service.PreviewAsync(id, " " + newName.ToLowerInvariant() + " ", None);
        var result = await Service.ChangeAsync(Rename(id, newName.ToLowerInvariant()), "lee", None);

        preview.Should().Be(new CustomerNameChangePreviewDto(CustomerNameChange.Rename, newName, null, OneOfEach));
        result.Should().Be(new CustomerNameChangeResultDto(CustomerNameChange.Rename, OneOfEach));
        (await CustomerOfAsync(id)).Should().Be((newName, oldName, "Y", "lee"));
        (await CustomerIdsOfAsync(documents)).Should().OnlyContain(c => c == id);
    }

    [DatabaseFact, Trait("Id", "BC-UC-016-T02"), Trait("Id", "SD-UT-312"), Trait("Id", "SD-UT-313")]
    public async Task AnExistingName_MovesTheDocumentsAndOpeningBalances_AndSetsTheCustomerNotInUse()
    {
        var fromName = NewName();
        var toName = NewName();
        var from = await CustomerAsync(fromName);
        var to = await CustomerAsync(toName);
        var moved = await DocumentsAsync(from);
        var kept = await DocumentsAsync(to);

        var preview = await Service.PreviewAsync(from, toName, None);
        var result = await Service.ChangeAsync(Merge(from, toName, to), "lee", None);

        preview.Should().Be(new CustomerNameChangePreviewDto(CustomerNameChange.Merge, toName, to, OneOfEach));
        result.Should().Be(new CustomerNameChangeResultDto(CustomerNameChange.Merge, OneOfEach));
        (await CustomerOfAsync(from)).Should().Be((fromName, fromName, CustomerNameChange.ValidFlagNo, "lee"));
        (await CustomerOfAsync(to)).Should().Be((toName, toName, "Y", "t"));
        (await CustomerIdsOfAsync(moved)).Should().OnlyContain(c => c == to);
        (await CustomerIdsOfAsync(kept)).Should().OnlyContain(c => c == to);
        (await Service.PreviewAsync(to, NewName(), None)).Counts.Should().Be(new CustomerNameChangeCountsDto(2, 2, 2, 2, 2));
    }

    [DatabaseFact, Trait("Id", "SD-UT-313")]
    public async Task ThePreview_ChangesNothing()
    {
        var fromName = NewName();
        var toName = NewName();
        var from = await CustomerAsync(fromName);
        await CustomerAsync(toName);
        var documents = await DocumentsAsync(from);

        await Service.PreviewAsync(from, toName, None);
        await Service.PreviewAsync(from, NewName(), None);

        (await CustomerOfAsync(from)).Should().Be((fromName, fromName, "Y", "t"));
        (await CustomerIdsOfAsync(documents)).Should().OnlyContain(c => c == from);
    }

    [DatabaseFact, Trait("Id", "BC-UC-016-T03"), Trait("Id", "SD-UT-310")]
    public async Task TheSameName_ABlankName_OrAnUnknownCustomer_ChangeNothing()
    {
        var name = NewName();
        var id = await CustomerAsync(name);

        (await CodeOfAsync(() => Service.ChangeAsync(new ChangeCustomerNameRequest { CustomerId = id, NewName = " " + name.ToLowerInvariant() }, "lee", None)))
            .Should().Be((CustomerNameChange.InvalidCode, CustomerNameChange.NewNameField));
        (await CodeOfAsync(() => Service.ChangeAsync(new ChangeCustomerNameRequest { CustomerId = id, NewName = "  " }, "lee", None)))
            .Should().Be((CustomerNameChange.InvalidCode, CustomerNameChange.NewNameField));
        (await CodeOfAsync(() => Service.ChangeAsync(new ChangeCustomerNameRequest { CustomerId = -1, NewName = NewName() }, "lee", None)))
            .Should().Be((CustomerNameChange.InvalidCode, CustomerNameChange.CustomerIdField));
        (await CodeOfAsync(() => Service.PreviewAsync(id, name, None)))
            .Should().Be((CustomerNameChange.InvalidCode, CustomerNameChange.NewNameField));
        (await CustomerOfAsync(id)).Should().Be((name, name, "Y", "t"));
    }

    [DatabaseFact, Trait("Id", "BC-UC-016-T05"), Trait("Id", "SD-UT-313")]
    public async Task AChangeTheUserDidNotConfirm_IsRefused_AndNothingChanges()
    {
        var name = NewName();
        var targetName = NewName();
        var freeName = NewName();
        var id = await CustomerAsync(name);
        var target = await CustomerAsync(targetName);
        var other = await CustomerAsync(NewName());
        var documents = await DocumentsAsync(id);

        ChangeCustomerNameRequest[] requests =
        [
            Rename(id, targetName), // confirmed as a rename, now a merge
            Merge(id, freeName, target), // confirmed as a merge, now a rename
            Merge(id, targetName, other), // confirmed with another target customer
            Merge(id, targetName, target) with { ExpectedTargetCustomerId = null },
            Rename(id, freeName) with { ExpectedMode = null },
            Merge(id, targetName, target) with { ExpectedMode = null },
        ];
        foreach (var request in requests)
        {
            await FluentActions.Awaiting(() => Service.ChangeAsync(request, "lee", None)).Should().ThrowAsync<ConcurrencyException>();
        }

        (await CustomerOfAsync(id)).Should().Be((name, name, "Y", "t"));
        (await CustomerOfAsync(target)).Should().Be((targetName, targetName, "Y", "t"));
        (await CustomerIdsOfAsync(documents)).Should().OnlyContain(c => c == id);
    }

    [DatabaseFact, Trait("Id", "BC-UC-016-T05"), Trait("Id", "SD-UT-313")]
    public async Task ATargetRenamedWhileTheChangeWaitsForItsLock_IsRefused_AndNothingChanges()
    {
        var name = NewName();
        var targetName = NewName();
        var id = await CustomerAsync(name);
        var target = await CustomerAsync(targetName);
        var documents = await DocumentsAsync(id);
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync("UPDATE bc_customer SET c_name = @name WHERE id = @target", new { name = NewName(), target }, transaction);

        var change = Service.ChangeAsync(Merge(id, targetName, target), "lee", None);
        await WaitUntilBlockedByAsync(connection.ProcessID);
        await transaction.CommitAsync();

        await FluentActions.Awaiting(() => change).Should().ThrowAsync<ConcurrencyException>();
        (await CustomerOfAsync(id)).Should().Be((name, name, "Y", "t"));
        (await CustomerIdsOfAsync(documents)).Should().OnlyContain(c => c == id);
    }

    [DatabaseFact, Trait("Id", "SD-UT-310")]
    public async Task TheNameCheck_ComesBeforeTheConfirmationCheck()
    {
        var name = NewName();
        var id = await CustomerAsync(name);

        (await CodeOfAsync(() => Service.ChangeAsync(new ChangeCustomerNameRequest { CustomerId = id, NewName = name }, "lee", None)))
            .Should().Be((CustomerNameChange.InvalidCode, CustomerNameChange.NewNameField));
    }

    // Until a session waits for a lock the given one holds
    private async Task WaitUntilBlockedByAsync(int processId)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await connection.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE @processId = ANY (pg_blocking_pids(pid)))", new { processId }))
            {
                return;
            }
            await Task.Delay(100);
        }
        throw new TimeoutException("The change never waited for the lock.");
    }

    private static ChangeCustomerNameRequest Rename(long id, string newName) =>
        new() { CustomerId = id, NewName = newName, ExpectedMode = CustomerNameChange.Rename };

    private static ChangeCustomerNameRequest Merge(long id, string newName, long targetId) =>
        new() { CustomerId = id, NewName = newName, ExpectedMode = CustomerNameChange.Merge, ExpectedTargetCustomerId = targetId };

    private static readonly CustomerNameChangeCountsDto OneOfEach = new(1, 1, 1, 1, 1);

    private static string NewName() => "RENAME " + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static async Task<(string, object)> CodeOfAsync(Func<Task> act)
    {
        var refused = (await act.Should().ThrowAsync<DomainException>()).Which;
        return (refused.Code, refused.Args[0]);
    }

    private async Task<long> CustomerAsync(string name)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.ExecuteScalarAsync<long>(
            """
            INSERT INTO bc_customer (c_name, price_level, valid_flag, created_by, updated_by)
            VALUES (@name, @name, 'Y', 't', 't') RETURNING id
            """, new { name });
    }

    private async Task<(string CName, string PriceLevel, string ValidFlag, string UpdatedBy)> CustomerOfAsync(long id)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<(string, string, string, string)>(
            "SELECT c_name, price_level, valid_flag, updated_by FROM bc_customer WHERE id = @id", new { id });
    }

    // One sales order, shipment, invoice, receipt and opening balance of the customer, by table
    private async Task<IReadOnlyList<(string Table, long Id)>> DocumentsAsync(long customerId)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var key = Guid.NewGuid().ToString("N");
        var parameters = new { customerId, key };
        const string Place = "SELECT id AS warehouse_id, business_place_id FROM bc_warehouse WHERE is_default";
        return
        [
            ("sd_sales_order", await connection.ExecuteScalarAsync<long>(
                $"""
                INSERT INTO sd_sales_order (so_no, customer_id, business_place_id, currency_code, exchange_rate, created_by, updated_by)
                SELECT @key, @customerId, w.business_place_id, 'USD', 1, 't', 't' FROM ({Place}) w RETURNING id
                """, parameters)),
            ("sd_shipment", await connection.ExecuteScalarAsync<long>(
                $"""
                INSERT INTO sd_shipment (ship_no, customer_id, ship_dt, warehouse_id, business_place_id, currency_code, exchange_rate,
                                         created_by, updated_by)
                SELECT @key, @customerId, DATE '2026-11-05', w.warehouse_id, w.business_place_id, 'USD', 1, 't', 't' FROM ({Place}) w
                RETURNING id
                """, parameters)),
            ("sd_sales_invoice", await connection.ExecuteScalarAsync<long>(
                $"""
                INSERT INTO sd_sales_invoice (dn_no, customer_id, warehouse_id, business_place_id, currency_code, exchange_rate, bal_amt,
                                              status, created_by, updated_by)
                SELECT @key, @customerId, w.warehouse_id, w.business_place_id, 'USD', 1, 10, 'OP', 't', 't' FROM ({Place}) w RETURNING id
                """, parameters)),
            ("sd_ar_receipt", await connection.ExecuteScalarAsync<long>(
                $"""
                INSERT INTO sd_ar_receipt (cls_ar_no, customer_id, cls_dt, pay_method, business_place_id, currency_code, exchange_rate,
                                           created_by, updated_by)
                SELECT @key, @customerId, DATE '2026-11-05', 'CHECK', w.business_place_id, 'USD', 1, 't', 't' FROM ({Place}) w
                RETURNING id
                """, parameters)),
            ("sd_customer_opening_balance", await connection.ExecuteScalarAsync<long>(
                """
                INSERT INTO sd_customer_opening_balance (no, customer_id, bal_amt, created_by, updated_by)
                VALUES (@key, @customerId, 5, 't', 't') RETURNING id
                """, parameters)),
        ];
    }

    private async Task<IReadOnlyList<long>> CustomerIdsOfAsync(IReadOnlyList<(string Table, long Id)> documents)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = new List<long>();
        foreach (var (table, id) in documents)
        {
            ids.Add(await connection.ExecuteScalarAsync<long>($"SELECT customer_id FROM {table} WHERE id = @id", new { id }));
        }
        return ids;
    }
}
