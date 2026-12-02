using System.Reflection;
using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Infrastructure.Tests.Common.Auth;

namespace QuroErp.Infrastructure.Tests.Common.Persistence;

/// <summary>
/// Every SQL constant of Infrastructure that uses a company table has the company condition (TASK-CORE-088, database.md "회사 키"):
/// <c>company_id =</c> / <c>company_id IN</c> in SELECT, UPDATE and DELETE, and <c>company_id</c> in the INSERT column list.
/// Company tables are the tables of the migrated schema with a company_id column (CORE-087-IT-01 keeps them equal to the
/// table definitions). SQL put together at run time is checked through its constant parts.
/// </summary>
[Collection(AuthSchemaDefinition.Name)]
public partial class CompanyFilterCheckTests(AuthSchemaFixture db)
{
    /// <summary>
    /// Classes written before the company key, with the task that moves them to the company condition. That task removes its
    /// classes from here; TASK-CORE-102 deletes the list once it is empty.
    /// </summary>
    private static readonly Dictionary<string, string> NotYetFiltered = new(StringComparer.Ordinal)
    {
        ["Common.DocumentNumbers.DocumentNumberRepository"] = "TASK-CORE-089",
        ["Common.Codes.CodeRepository"] = "TASK-CORE-091",
        ["Mm.Inventory.InventoryRepository"] = "TASK-CORE-091",
        ["Mm.Inventory.InventorySettingRepository"] = "TASK-CORE-091",
        ["Mm.Inventory.SetComponentRepository"] = "TASK-CORE-091",
        ["Mm.Inventory.StockBalanceSql"] = "TASK-CORE-091",
        ["Mm.Inventory.StockKeys"] = "TASK-CORE-091",
        ["Mm.Lots.LotRepository"] = "TASK-CORE-091",
        ["Bc.UserProfiles.UserProfileRepository"] = "TASK-CORE-092",
        ["Bc.Users.UserRepository"] = "TASK-CORE-092",
        ["Common.Auth.AppUserRepository"] = "TASK-CORE-092",
        ["Common.Auth.AutoLoginTokenRepository"] = "TASK-CORE-092",
        ["Common.Auth.PasswordHistoryRepository"] = "TASK-CORE-092",
        ["Common.Auth.UserLoginLogRepository"] = "TASK-CORE-092",
        ["Bc.Codes.CodeMajorRepository"] = "TASK-CORE-093",
        ["Bc.Codes.CodeMinorRepository"] = "TASK-CORE-093",
        ["Bc.Menus.MenuRepository"] = "TASK-CORE-093",
        ["Bc.Roles.RoleRepository"] = "TASK-CORE-093",
        ["Bc.BusinessPlaces.BusinessPlaceRepository"] = "TASK-CORE-094",
        ["Bc.Companies.CompanyRepository"] = "TASK-CORE-094",
        ["Bc.FieldPolicies.FieldPolicyRepository"] = "TASK-CORE-094",
        ["Bc.Localization.ExchangeRateRepository"] = "TASK-CORE-094",
        ["Bc.Localization.LocalizationRepository"] = "TASK-CORE-094",
        ["Bc.Localization.LocalizationSettingRepository"] = "TASK-CORE-094",
        ["Bc.Tax.TaxAreaRepository"] = "TASK-CORE-094",
        ["Bc.Tax.TaxCodeRepository"] = "TASK-CORE-094",
        ["Bc.Tax.TaxRepository"] = "TASK-CORE-094",
        ["Bc.Items.AlternateItemGroupRepository"] = "TASK-CORE-095",
        ["Bc.Items.AlternateItemRepository"] = "TASK-CORE-095",
        ["Bc.Items.ItemRepository"] = "TASK-CORE-095",
        ["Bc.PurchasePrices.PurchasePriceRepository"] = "TASK-CORE-095",
        ["Bc.SalesPrices.SalesPriceRepository"] = "TASK-CORE-095",
        ["Bc.SetItems.SetItemRepository"] = "TASK-CORE-095",
        ["Mm.Locations.LocationRepository"] = "TASK-CORE-096",
        ["Mm.Vendors.VendorRepository"] = "TASK-CORE-096",
        ["Mm.Warehouses.WarehouseRepository"] = "TASK-CORE-096",
        ["Mm.GoodsReceipts.GoodsReceiptRepository"] = "TASK-CORE-097",
        ["Mm.PurchaseOrders.PurchaseOrderRepository"] = "TASK-CORE-097",
        ["Mm.SupplierInvoices.SupplierInvoiceRepository"] = "TASK-CORE-097",
        ["Mm.Labels.LabelFormatRepository"] = "TASK-CORE-098",
        ["Mm.Labels.LabelPrintHistoryRepository"] = "TASK-CORE-098",
        ["Mm.Labels.LabelPrintRepository"] = "TASK-CORE-098",
        ["Mm.Labels.LabelTargetRepository"] = "TASK-CORE-098",
        ["Mm.Lots.LotTraceRepository"] = "TASK-CORE-098",
        ["Mm.Pallets.PalletRepository"] = "TASK-CORE-098",
        ["Mm.StockTransfers.StockTransferRepository"] = "TASK-CORE-098",
        ["Sd.Customers.CustomerRepository"] = "TASK-CORE-099",
        ["Sd.SalesOrders.SalesOrderRepository"] = "TASK-CORE-099",
        ["Sd.Assemblies.AssemblyRepository"] = "TASK-CORE-100",
        ["Sd.SalesInvoices.SalesInvoiceRepository"] = "TASK-CORE-100",
        ["Sd.Shipments.ShipmentRepository"] = "TASK-CORE-100",
    };

    /// <summary>
    /// Statements that run before the company is known, by design. They stay after TASK-CORE-102.
    /// </summary>
    private static readonly Dictionary<string, string> CompanyAgnostic = new(StringComparer.Ordinal)
    {
        // An API key belongs to one company and is found by its hash; the row found decides the company (security.md)
        ["Common.Auth.ApiClientRepository.SelectByKeyHash"] = "API key lookup",
    };

    [DatabaseFact, Trait("Id", "CORE-088-IT-05")]
    public async Task EverySqlOnACompanyTable_HasTheCompanyCondition_ExceptTheClassesStillToMove()
    {
        var companyTables = await CompanyTablesAsync();

        var missing = SqlConstants()
            .SelectMany(c => Statements(c.Sql).Select(s => (c.Class, c.Field, Statement: s)))
            .Where(s => !CompanyAgnostic.ContainsKey($"{s.Class}.{s.Field}"))
            .Where(s => UsesAny(s.Statement, companyTables) && !HasCompanyCondition(s.Statement))
            .ToList();
        var classes = missing.Select(m => m.Class).ToHashSet(StringComparer.Ordinal);

        // Joined, so the message lists every statement and not only the first
        string.Join(Environment.NewLine, missing.Where(m => !NotYetFiltered.ContainsKey(m.Class)).Select(m => $"{m.Class}.{m.Field}").Distinct())
            .Should().BeEmpty("SQL on a company table needs company_id = @CompanyId (INSERT: a company_id value)");
        string.Join(Environment.NewLine, NotYetFiltered.Keys.Where(c => !classes.Contains(c)))
            .Should().BeEmpty("a class whose SQL has the company condition leaves the list");
    }

    [Theory, Trait("Id", "CORE-088-UT-02")]
    [InlineData("SELECT id FROM bc_item WHERE id = @Id", false)]
    [InlineData("SELECT id FROM bc_item WHERE id = @Id AND company_id = @CompanyId", true)]
    [InlineData("SELECT i.id FROM bc_item i JOIN bc_unit u ON u.id = i.unit_id WHERE i.company_id=@CompanyId", true)]
    [InlineData("UPDATE bc_item SET item_cd = @ItemCd WHERE id = @Id", false)]
    [InlineData("DELETE FROM bc_item WHERE company_id IN (SELECT 1)", true)]
    [InlineData("INSERT INTO bc_item (item_cd) VALUES (@ItemCd)", false)]
    [InlineData("INSERT INTO bc_item (company_id, item_cd) VALUES (@CompanyId, @ItemCd)", true)]
    [InlineData("SELECT id FROM bc_item WHERE id = @Id -- company_id = @CompanyId", false)]
    [InlineData("SELECT company_id FROM bc_item WHERE id = @Id", false)]
    public void TheCheck_FindsTheConditionOnlyWhereTheSqlHasIt(string sql, bool expected)
    {
        UsesAny(sql, ["bc_item"]).Should().BeTrue();
        HasCompanyCondition(sql).Should().Be(expected);
    }

    private async Task<HashSet<string>> CompanyTablesAsync()
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var tables = await connection.QueryAsync<string>(
            "SELECT table_name FROM information_schema.columns WHERE table_schema = current_schema() AND column_name = 'company_id'");
        return tables.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>String constants of every Infrastructure type; a nested type counts as its outermost class.</summary>
    private static IEnumerable<(string Class, string Field, string Sql)> SqlConstants() =>
        typeof(QuroErp.Infrastructure.DependencyInjection).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(f => (Outermost(t).FullName!["QuroErp.Infrastructure.".Length..], f.Name, (string)f.GetRawConstantValue()!)));

    private static Type Outermost(Type type) => type.DeclaringType is null ? type : Outermost(type.DeclaringType);

    // SQL comments go first: a company_id written in a comment is not a condition
    private static IEnumerable<string> Statements(string sql) =>
        LineComment().Replace(sql, "").Split(';').Where(s => !string.IsNullOrWhiteSpace(s));

    private static bool UsesAny(string statement, IReadOnlyCollection<string> tables) =>
        TableReference().Matches(statement).Any(m => tables.Contains(m.Groups[1].Value.ToLowerInvariant()));

    private static bool HasCompanyCondition(string statement)
    {
        var sql = LineComment().Replace(statement, "");
        var insert = InsertColumns().Match(sql);
        return insert.Success
            ? CompanyColumn().IsMatch(insert.Groups[1].Value)
            : CompanyCondition().IsMatch(sql);
    }

    [GeneratedRegex(@"--[^\n]*")]
    private static partial Regex LineComment();

    [GeneratedRegex(@"\b(?:FROM|JOIN|INTO|UPDATE)\s+([a-z_][a-z0-9_]*)", RegexOptions.IgnoreCase)]
    private static partial Regex TableReference();

    [GeneratedRegex(@"\bINSERT\s+INTO\s+[a-z_][a-z0-9_]*\s*\(([^)]*)\)", RegexOptions.IgnoreCase)]
    private static partial Regex InsertColumns();

    [GeneratedRegex(@"\bcompany_id\b")]
    private static partial Regex CompanyColumn();

    [GeneratedRegex(@"\bcompany_id\s*(?:=|\bIN\b)", RegexOptions.IgnoreCase)]
    private static partial Regex CompanyCondition();
}
