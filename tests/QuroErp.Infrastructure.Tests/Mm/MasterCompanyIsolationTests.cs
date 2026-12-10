using System.Data;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.Locations;
using QuroErp.Application.Mm.Vendors;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Domain.Mm.Locations;
using QuroErp.Domain.Mm.Vendors;
using QuroErp.Domain.Mm.Warehouses;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Mm;

/// <summary>
/// Two companies in one database: each has its own vendors, warehouses and Locations, the same codes may be used in both, the
/// default and consignment warehouse rules hold per company, and neither reads or changes the other's rows (TASK-CORE-096,
/// vendor.md, warehouse.md, location.md, database.md "회사 키"). Every test rolls back.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public class MasterCompanyIsolationTests(AuthSchemaFixture db)
{
    private const string VendorName = "ISO VENDOR";
    private const string WarehouseCode = "ISO-WH";

    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly VendorFields Fields = new(
        Phone1: "555", ZipCode: "1", ShipZipCode: "1", Terms: "NET_30", ValidFlag: "Y", VendorPrice: "ISOVP", BusinessRegNo: "1234567890");

    [DatabaseFact, Trait("Id", "CORE-096-IT-01"), Trait("Rule", "MM-BR-852"), Trait("Rule", "MM-BR-701")]
    public async Task BothCompanies_UseTheSameVendorNameAndWarehouseCode_ButNotTwiceInOneCompany()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var vendors = db.Get<IVendorRepository>();
        var warehouses = db.Get<IWarehouseRepository>();

        var usVendor = await vendors.InsertAsync(Vendor.Restore(0, VendorName, Fields), "t", us, tx, None);
        (await vendors.NameExistsAsync(VendorName, kr, tx, None)).Should().BeFalse();
        var krVendor = await vendors.InsertAsync(Vendor.Restore(0, VendorName, Fields), "t", kr, tx, None);
        var usWarehouse = await warehouses.InsertAsync(Warehouse(WarehouseCode), "t", us, tx, None);
        var krWarehouse = await warehouses.InsertAsync(Warehouse(WarehouseCode), "t", kr, tx, None);

        usVendor.Should().NotBe(krVendor);
        usWarehouse.Should().NotBe(krWarehouse);
        (await vendors.NameExistsAsync(VendorName, kr, tx, None)).Should().BeTrue();
        (await vendors.SearchAsync(new VendorSearch("ISO VEN", null, 0, 50), kr, tx, None)).Items.Should().ContainSingle()
            .Which.Id.Should().Be(krVendor);
        (await warehouses.FindAllAsync(false, kr, tx, None)).Select(w => w.WarehouseCode).Should().Equal("CONSIGN", WarehouseCode, "MAIN");

        (await RefusedAsync(tx, () => vendors.InsertAsync(Vendor.Restore(0, VendorName, Fields), "t", kr, tx, None)))
            .Should().Be("uq_bc_vendor_company_id_v_name");
        (await RefusedAsync(tx, () => warehouses.InsertAsync(Warehouse(WarehouseCode), "t", kr, tx, None)))
            .Should().Be("uq_bc_warehouse_company_id_warehouse_code");
    }

    [DatabaseFact, Trait("Id", "CORE-096-IT-02"), Trait("Rule", "MM-BR-702"), Trait("Rule", "MM-BR-709"), Trait("Rule", "BC-BR-321")]
    public async Task DefaultAndConsignmentWarehouse_ArePerCompany_AndANewWarehouseGetsItsCompanysBusinessPlace()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var warehouses = db.Get<IWarehouseRepository>();

        var usConsignment = await warehouses.FindConsignmentAsync(us, tx, None);
        var krConsignment = await warehouses.FindConsignmentAsync(kr, tx, None);
        krConsignment!.Id.Should().NotBe(usConsignment!.Id);

        // Moving the default in one company leaves the other company's default as it is
        await warehouses.ClearDefaultAsync("t", kr, tx, None);
        var krDefault = await warehouses.InsertAsync(Warehouse("ISO-DEF") with { IsDefault = true }, "t", kr, tx, None);
        (await warehouses.FindAllAsync(false, us, tx, None)).Should().ContainSingle(w => w.IsDefault).Which.WarehouseCode.Should().Be("MAIN");
        (await warehouses.FindAllAsync(false, kr, tx, None)).Should().ContainSingle(w => w.IsDefault).Which.Id.Should().Be(krDefault);

        (await RefusedAsync(tx, () => warehouses.InsertAsync(Warehouse("ISO-DEF2") with { IsDefault = true }, "t", kr, tx, None)))
            .Should().Be("ux_bc_warehouse_company_id_is_default");
        (await RefusedAsync(tx, () => warehouses.InsertAsync(
                Warehouse("CONSIGN2") with { WarehouseType = WarehouseTypes.Consignment }, "t", kr, tx, None)))
            .Should().Be("ux_bc_warehouse_company_id_warehouse_type");

        (await tx.Connection!.QueryAsync<string>(
            """
            SELECT concat_ws(' ', w.company_id, p.company_id, l.company_id, l.location_code)
            FROM bc_warehouse w JOIN bc_business_place p ON p.id = w.business_place_id JOIN bc_location l ON l.warehouse_id = w.id
            WHERE w.id = @krDefault
            """,
            new { krDefault }, tx)).Should().Equal($"{kr} {kr} {kr} *");
    }

    [DatabaseFact, Trait("Id", "CORE-096-IT-03")]
    public async Task OneCompany_CannotReadChangeOrDeleteTheOthersVendorsWarehousesOrLocations()
    {
        await using var uow = await db.Get<IUnitOfWorkFactory>().BeginAsync(None);
        var tx = uow.Transaction;
        var (us, kr) = await TwoCompaniesAsync(tx);
        var vendors = db.Get<IVendorRepository>();
        var warehouses = db.Get<IWarehouseRepository>();
        var locations = db.Get<ILocationRepository>();

        var vendorId = await vendors.InsertAsync(Vendor.Restore(0, VendorName, Fields), "t", us, tx, None);
        var vendor = (await vendors.FindAsync(vendorId, false, us, tx, None))!;
        var warehouseId = await warehouses.InsertAsync(Warehouse(WarehouseCode), "t", us, tx, None);
        await locations.InsertAsync(new LocationState(0, warehouseId, "A-01", "Shelf", false, true, null), "t", us, tx, None);
        var location = (await locations.FindAsync(warehouseId, "A-01", false, us, tx, None)).Single();

        // Vendor: not found, not changed, not deleted, not in use, and not next to the other company's vendors
        (await vendors.FindAsync(vendorId, true, kr, tx, None)).Should().BeNull();
        (await vendors.FindAdjacentAsync(vendorId, true, kr, tx, None)).Should().BeNull();
        (await vendors.UpdateAsync(Vendor.Restore(vendorId, VendorName, Fields), vendor.UpdatedAt, "t", kr, tx, None)).Should().BeFalse();
        (await vendors.DeleteAsync(vendorId, vendor.UpdatedAt, kr, tx, None)).Should().BeFalse();
        (await vendors.FindNamesByBusinessRegNoAsync("1234567890", null, kr, tx, None)).Should().BeEmpty();

        // Warehouse: not listed, not changed, not deleted
        (await warehouses.FindAllAsync(false, kr, tx, None)).Should().NotContain(w => w.Id == warehouseId);
        (await warehouses.FindOptionsAsync(true, true, kr, tx, None)).Should().NotContain(w => w.Id == warehouseId);
        await warehouses.UpdateAsync(Warehouse(WarehouseCode) with { Id = warehouseId, WarehouseName = "Changed" }, "t", kr, tx, None);
        await warehouses.DeleteAsync([warehouseId], kr, tx, None);

        // Location: the warehouse is unknown, its Locations are not found, locked, changed or deleted
        (await locations.WarehouseExistsAsync(warehouseId, kr, tx, None)).Should().BeFalse();
        (await locations.FindAsync(warehouseId, null, true, kr, tx, None)).Should().BeEmpty();
        (await locations.FindOptionsAsync(warehouseId, kr, tx, None)).Should().BeEmpty();
        (await locations.LockAsync([location.Id], [warehouseId], kr, tx, None)).Should().BeEmpty();
        await locations.UpdateAsync(new LocationState(location.Id, warehouseId, "A-01", "Changed", false, true, null), "t", kr, tx, None);
        await locations.DeleteAsync([location.Id], kr, tx, None);

        (await vendors.FindAsync(vendorId, false, us, tx, None))!.Fields.Should().Be(vendor.Fields);
        (await warehouses.FindAllAsync(false, us, tx, None)).Should().ContainSingle(w => w.Id == warehouseId)
            .Which.WarehouseName.Should().Be("Name " + WarehouseCode);
        (await locations.FindAsync(warehouseId, null, true, us, tx, None)).Select(l => (l.LocationCode, l.LocationName))
            .Should().Equal(("*", null), ("A-01", "Shelf"));
    }

    private static WarehouseState Warehouse(string code) =>
        new(0, code, "Name " + code, false, true, WarehouseTypes.Normal, null);

    // The fixture company and a second one with its basic data (business place, MAIN and CONSIGN); the transaction rolls both back
    private async Task<(long Us, long Kr)> TwoCompaniesAsync(IDbTransaction tx)
    {
        var kr = await tx.Connection!.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES ('ISO-KR', 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
            """,
            transaction: tx);
        await tx.Connection!.ExecuteAsync("SELECT sys_create_company_basic_data(@kr)", new { kr }, tx);
        return (db.Company.CompanyId, kr);
    }

    // Runs a write that a unique key refuses inside a savepoint, so the test transaction goes on
    private static async Task<string?> RefusedAsync(IDbTransaction tx, Func<Task> write)
    {
        await tx.Connection!.ExecuteAsync("SAVEPOINT refused", transaction: tx);
        try
        {
            await write();
            return null;
        }
        catch (PostgresException e)
        {
            return e.ConstraintName;
        }
        finally
        {
            await tx.Connection!.ExecuteAsync("ROLLBACK TO SAVEPOINT refused", transaction: tx);
        }
    }
}
