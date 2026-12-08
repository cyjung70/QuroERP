using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Contracts.Common.Auth;
using QuroERP.Database;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using Xunit.Abstractions;

namespace QuroErp.Infrastructure.Tests.Common.Isolation;

/// <summary>
/// Company isolation through the API (TASK-CORE-102, database.md "회사 키", security.md "회사 격리"): two companies in one database,
/// each signed in with its own admin. For every finished endpoint with an id, the other company does not see the MAIN row in its
/// list, cannot read it (404, or 400 where the API answers an id of another company like a value not in use), and cannot change or
/// delete it (404), and the MAIN row stays as it was. The data is committed, so the class has its own schema.
/// </summary>
public sealed class CompanyIsolationApiTests(CompanyIsolationApiFixture api, ITestOutputHelper output)
    : IClassFixture<CompanyIsolationApiFixture>
{

    /// <summary>
    /// A finished endpoint with an id: its base route, the MAIN id, whether it has PUT and DELETE, whether it has GET by id (else MAIN
    /// reads the row from the list), and how it answers a read of the other company's id.
    /// </summary>
    public sealed record Endpoint(
        string Name, string Base, Func<MainRows, long> Id, bool Put, bool Delete, bool List = true, bool GetById = true,
        HttpStatusCode Read = HttpStatusCode.NotFound, string Path = "", string[]? NotInPutBody = null);

    /// <summary>The MAIN rows the sweep asks for.</summary>
    public sealed record MainRows(
        long User, long Role, long BusinessPlace, long Item, long TaxArea, long Vendor, long PurchaseOrder, long GoodsReceipt,
        long SupplierInvoice, long Customer, long SalesOrder, long Shipment, long SalesInvoice, long Pallet, long StockTransfer, long Assembly,
        long ApPayment, long ArReceipt, long CreditMemo, long StockCount);

    // Endpoints that exist today
    private static readonly Endpoint[] Endpoints =
    [
        new("users", "api/bc/users", r => r.User, Put: true, Delete: false),
        // A role that is not the company's is answered like a role not in use (400 BC-E-211)
        new("role menus", "api/sys/roles", r => r.Role, Put: false, Delete: false, List: false, Read: HttpStatusCode.BadRequest, Path: "/menus"),
        // No GET by id: the list holds every place of the company
        new("business places", "api/bc/business-places", r => r.BusinessPlace, Put: true, Delete: false, GetById: false,
            NotInPutBody: ["id", "businessPlaceCode", "isDefault", "createdAt", "createdBy", "updatedBy"]),
        new("items", "api/bc/items", r => r.Item, Put: true, Delete: true),
        new("tax areas", "api/bc/tax-areas", r => r.TaxArea, Put: true, Delete: true),
        new("vendors", "api/mm/vendors", r => r.Vendor, Put: true, Delete: true),
        new("purchase orders", "api/mm/purchase-orders", r => r.PurchaseOrder, Put: true, Delete: true),
        new("goods receipts", "api/mm/goods-receipts", r => r.GoodsReceipt, Put: true, Delete: true),
        new("supplier invoices", "api/mm/supplier-invoices", r => r.SupplierInvoice, Put: true, Delete: true),
        new("payments", "api/mm/ap-payments", r => r.ApPayment, Put: true, Delete: true),
        new("receipts", "api/sd/ar-receipts", r => r.ArReceipt, Put: true, Delete: true),
        new("customers", "api/sd/customers", r => r.Customer, Put: true, Delete: true),
        new("sales orders", "api/sd/sales-orders", r => r.SalesOrder, Put: true, Delete: true),
        new("shipments", "api/sd/shipments", r => r.Shipment, Put: true, Delete: false),
        new("sales invoices", "api/sd/sales-invoices", r => r.SalesInvoice, Put: true, Delete: true),
        new("credit memos", "api/sd/credit-memos", r => r.CreditMemo, Put: true, Delete: true),
        // The invoice's Credit Memo applications: no list and no delete; a PUT of the window's values saves no line
        new("credit applications", "api/sd/sales-invoices", r => r.SalesInvoice, Put: true, Delete: false, List: false,
            Path: "/credit-applications", NotInPutBody: ["clsDt"]),
        new("pallets", "api/mm/pallets", r => r.Pallet, Put: false, Delete: false),
        new("stock transfers", "api/mm/stock-transfers", r => r.StockTransfer, Put: true, Delete: true),
        new("stock counts", "api/mm/stock-counts", r => r.StockCount, Put: true, Delete: true),
        new("assemblies", "api/sd/assemblies", r => r.Assembly, Put: false, Delete: false),
    ];

    public static TheoryData<string> EndpointNames() => [.. Endpoints.Select(e => e.Name)];

    [DatabaseTheory, Trait("Id", "CORE-102-IT-01")]
    [MemberData(nameof(EndpointNames))]
    public async Task TheOtherCompany_NeitherSeesNorChangesNorDeletesTheMainRow(string name)
    {
        var endpoint = Endpoints.Single(e => e.Name == name);
        var id = endpoint.Id(api.Rows);
        var path = $"{endpoint.Base}/{id}{endpoint.Path}";

        // MAIN reads its own row, so the id and the route are real
        var before = await ReadOwnAsync(endpoint, path, id);

        if (endpoint.GetById)
        {
            using var read = await api.Other.GetAsync(path);
            read.StatusCode.Should().Be(endpoint.Read, $"the other company reads {path}");
        }

        if (endpoint.List)
        {
            // MAIN's list has the row, so the other company's list would show it if it were not filtered by company
            using var ownList = await api.Main.GetAsync(endpoint.Base);
            ownList.StatusCode.Should().Be(HttpStatusCode.OK);
            Ids(JsonDocument.Parse(await ownList.Content.ReadAsStringAsync()).RootElement).Should().Contain(id, $"{name} list of MAIN");
            using var list = await api.Other.GetAsync(endpoint.Base);
            list.StatusCode.Should().Be(HttpStatusCode.OK);
            Ids(JsonDocument.Parse(await list.Content.ReadAsStringAsync()).RootElement).Should().NotContain(id, $"{name} list of the other company");
        }

        if (endpoint.Put)
        {
            // The MAIN row's own values, sent by the other company
            var body = JsonNode.Parse(before)!.AsObject();
            foreach (var property in endpoint.NotInPutBody ?? [])
            {
                body.Remove(property);
            }
            using var put = await api.Other.PutAsync(path, new StringContent(body.ToJsonString(), null, "application/json"));
            output.WriteLine($"PUT {path}: {(int)put.StatusCode} {await put.Content.ReadAsStringAsync()}");
            put.StatusCode.Should().Be(HttpStatusCode.NotFound, $"the other company changes {path}");
        }
        if (endpoint.Delete)
        {
            var root = JsonDocument.Parse(before).RootElement;
            // A document with lines keeps updatedAt in its header
            var audit = root.TryGetProperty("updatedAt", out _) ? root : root.GetProperty("header");
            var updatedAt = audit.GetProperty("updatedAt").GetString();
            using var delete = await api.Other.DeleteAsync($"{path}?updatedAt={Uri.EscapeDataString(updatedAt!)}");
            output.WriteLine($"DELETE {path}: {(int)delete.StatusCode} {await delete.Content.ReadAsStringAsync()}");
            delete.StatusCode.Should().Be(HttpStatusCode.NotFound, $"the other company deletes {path}");
        }

        (await ReadOwnAsync(endpoint, path, id)).Should().Be(before, $"the MAIN {name} row stays as it was");
    }

    // The MAIN row as MAIN reads it: by id, or the row with the id in the list
    private async Task<string> ReadOwnAsync(Endpoint endpoint, string path, long id)
    {
        using var own = await api.Main.GetAsync(endpoint.GetById ? path : endpoint.Base);
        var body = await own.Content.ReadAsStringAsync();
        own.StatusCode.Should().Be(HttpStatusCode.OK, $"MAIN reads its own {endpoint.Name} row ({body})");
        return endpoint.GetById
            ? body
            : JsonDocument.Parse(body).RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == id).GetRawText();
    }

    // Every "id" in a list response, at any depth
    private static IEnumerable<long> Ids(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name == "id" && property.Value.ValueKind == JsonValueKind.Number)
                    {
                        yield return property.Value.GetInt64();
                    }
                    foreach (var id in Ids(property.Value))
                    {
                        yield return id;
                    }
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var id in Ids(item))
                    {
                        yield return id;
                    }
                }
                break;
        }
    }
}

/// <summary>
/// Its own migrated schema with the MAIN company, a second company ISO-KR with its basic data, an admin in each, one MAIN row of
/// each kind, and the API signed in as each admin. Made once for the class; the schema is dropped at the end.
/// </summary>
public sealed class CompanyIsolationApiFixture : IAsyncLifetime, IDisposable
{
    private const string Password = "Isolation-Pass-1";
    private const string OtherCompany = "ISO-KR";

    private static readonly DateOnly Day = new(2026, 11, 20);

    private readonly AuthSchemaFixture _db = new();
    private RealDbApiFactory? _factory;

    public HttpClient Main { get; private set; } = null!;

    public HttpClient Other { get; private set; } = null!;

    public CompanyIsolationApiTests.MainRows Rows { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(TestDatabase.ConnectionString))
        {
            return;
        }
        await using (var connection = new NpgsqlConnection(_db.ConnectionString))
        {
            var other = await connection.QuerySingleAsync<long>(
                """
                INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                        created_by, updated_by)
                VALUES (@OtherCompany, 'Isolation KR', 'KR', 'KRW', 'ko', 'Asia/Seoul', 'LINE', 't', 't') RETURNING id
                """,
                new { OtherCompany });
            await connection.ExecuteAsync("SELECT sys_create_company_basic_data(@other)", new { other });
        }
        await AdminAccount.CreateOrResetAsync(_db.ConnectionString, "iso_main", Password, "MAIN", CancellationToken.None);
        await AdminAccount.CreateOrResetAsync(_db.ConnectionString, "iso_kr", Password, OtherCompany, CancellationToken.None);
        await using (var connection = new NpgsqlConnection(_db.ConnectionString))
        {
            await connection.ExecuteAsync(
                "UPDATE sys_app_user SET must_change_password = false, password_changed_at = now() WHERE userid IN ('iso_main', 'iso_kr')");
            Rows = await MainRowsAsync(connection);
        }

        _factory = new RealDbApiFactory(_db.ConnectionString);
        Main = await SignInAsync("MAIN", "iso_main");
        Other = await SignInAsync(OtherCompany, "iso_kr");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        Main?.Dispose();
        Other?.Dispose();
        _factory?.Dispose();
        _db.Dispose();
    }

    private async Task<HttpClient> SignInAsync(string companyCode, string userId)
    {
        var client = _factory!.CreateClient();
        using var response = await client.PostAsJsonAsync(AuthRoutes.Login, new LoginRequest(companyCode, userId, Password));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var login = (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
        login.MustChangePassword.Should().BeFalse();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    // One row of each kind in MAIN, on the basic data the company setup made (default warehouse and business place, NONE tax code)
    private static Task<CompanyIsolationApiTests.MainRows> MainRowsAsync(NpgsqlConnection connection) =>
        connection.QuerySingleAsync<CompanyIsolationApiTests.MainRows>(
            """
            WITH co AS (SELECT id FROM bc_company WHERE company_code = 'MAIN'),
                 k AS (SELECT w.id AS warehouse_id, loc.id AS location_id, b.id AS place_id, x.id AS tax_id
                       FROM co
                       JOIN bc_warehouse w ON w.company_id = co.id AND w.is_default
                       JOIN bc_location loc ON loc.warehouse_id = w.id AND loc.location_code = '*'
                       JOIN bc_business_place b ON b.company_id = co.id AND b.is_default
                       JOIN bc_tax_code x ON x.company_id = co.id AND x.tax_code = 'NONE'),
                 w2 AS (SELECT w.id, l.id AS location_id
                        FROM bc_warehouse w
                        JOIN co ON co.id = w.company_id
                        JOIN bc_location l ON l.warehouse_id = w.id AND l.location_code = '*'
                        WHERE NOT w.is_default
                        ORDER BY w.id
                        LIMIT 1),
                 u AS (SELECT u.id, u.role_id FROM sys_app_user u, co WHERE u.company_id = co.id AND u.userid = 'iso_main'),
                 i AS (INSERT INTO bc_item (company_id, item_cd, item_name, type, created_by, updated_by)
                       SELECT co.id, 'ISO-API-ITEM', 'Bolt', 'INVENTORY', 't', 't' FROM co RETURNING id),
                 lt AS (INSERT INTO mm_lot (company_id, item_id, lot_no, created_by, updated_by)
                        SELECT co.id, i.id, '*', 't', 't' FROM co, i RETURNING id),
                 ta AS (INSERT INTO bc_tax_area (company_id, tax_area_code, tax_area_name, state_code, created_by, updated_by)
                        SELECT co.id, 'ISO-TA', 'Isolation area', 'CA', 't', 't' FROM co RETURNING id),
                 v AS (INSERT INTO bc_vendor (company_id, v_name, currency_code, created_by, updated_by)
                       SELECT co.id, 'ISO API VENDOR', 'USD', 't', 't' FROM co RETURNING id),
                 p AS (INSERT INTO mm_purchase_order (company_id, po_no, status, vendor_id, po_dt, currency_code, exchange_rate,
                                                      business_place_id, created_by, updated_by)
                       SELECT co.id, 'ISO-API-PO', 'PO', v.id, @Day, 'USD', 1, k.place_id, 't', 't' FROM co, v, k RETURNING id),
                 pl AS (INSERT INTO mm_purchase_order_line (company_id, purchase_order_id, seq, item_id, po_qty, po_prc, po_amt,
                                                            tax_code_id, warehouse_id, created_by, updated_by)
                        SELECT co.id, p.id, 1, i.id, 10, 2, 20, k.tax_id, k.warehouse_id, 't', 't' FROM co, p, i, k),
                 g AS (INSERT INTO mm_goods_receipt (company_id, gr_no, type, vendor_id, gr_dt, warehouse_id, currency_code, exchange_rate,
                                                     business_place_id, created_by, updated_by)
                       SELECT co.id, 'ISO-API-GR', 'ITEM', v.id, @Day, k.warehouse_id, 'USD', 1, k.place_id, 't', 't'
                       FROM co, v, k RETURNING id),
                 gl AS (INSERT INTO mm_goods_receipt_line (company_id, goods_receipt_id, seq, item_id, warehouse_id, location_id, lot_id,
                                                           gr_qty, gr_prc, gr_amt, tax_code_id, created_by, updated_by)
                        SELECT co.id, g.id, 1, i.id, k.warehouse_id, k.location_id, lt.id, 4, 2, 8, k.tax_id, 't', 't' FROM co, g, i, lt, k),
                 si AS (INSERT INTO mm_supplier_invoice (company_id, invoice_no, vendor_id, business_place_id, ref_no, invoice_dt, due_dt,
                                                         currency_code, exchange_rate, created_by, updated_by)
                        SELECT co.id, 'ISO-API-SI', v.id, k.place_id, 'ISO-REF', @Day, @Day, 'USD', 1, 't', 't' FROM co, v, k RETURNING id),
                 ap AS (INSERT INTO mm_ap_payment (company_id, cls_ap_no, vendor_id, pay_method, cls_dt, pay_amt, currency_code, exchange_rate,
                                                   business_place_id, created_by, updated_by)
                        SELECT co.id, 'ISO-API-CP', v.id, 'CHECK', @Day, 5, 'USD', 1, k.place_id, 't', 't' FROM co, v, k RETURNING id),
                 c AS (INSERT INTO bc_customer (company_id, c_name, created_by, updated_by)
                       SELECT co.id, 'ISO API CUSTOMER', 't', 't' FROM co RETURNING id),
                 o AS (INSERT INTO sd_sales_order (company_id, so_no, status, customer_id, so_dt, currency_code, exchange_rate, billing_flow,
                                                   business_place_id, created_by, updated_by)
                       SELECT co.id, 'ISO-API-SO', 'SO', c.id, @Day, 'USD', 1, 'SHIP_THEN_BILL', k.place_id, 't', 't' FROM co, c, k RETURNING id),
                 ol AS (INSERT INTO sd_sales_order_line (company_id, sales_order_id, seq, item_id, so_qty, so_prc, so_amt, tax_code_id, dn_qty,
                                                         ship_qty, created_by, updated_by)
                        SELECT co.id, o.id, 1, i.id, 5, 2, 10, k.tax_id, 0, 0, 't', 't' FROM co, o, i, k RETURNING id),
                 d AS (INSERT INTO sd_sales_invoice (company_id, dn_no, type, status, customer_id, dn_dt, warehouse_id, currency_code,
                                                     exchange_rate, business_place_id, billing_flow, tot_dn_amt, bal_amt, created_by, updated_by)
                       SELECT co.id, 'ISO-API-IV', 'IV', 'OP', c.id, @Day, k.warehouse_id, 'USD', 1, k.place_id, 'BILL_THEN_SHIP', 6, 6, 't', 't'
                       FROM co, c, k RETURNING id),
                 cr AS (INSERT INTO sd_ar_receipt (company_id, cls_ar_no, customer_id, pay_method, cls_dt, receive_amt, currency_code,
                                                   exchange_rate, business_place_id, created_by, updated_by)
                        SELECT co.id, 'ISO-API-CR', c.id, 'CHECK', @Day, 5, 'USD', 1, k.place_id, 't', 't' FROM co, c, k RETURNING id),
                 dl AS (INSERT INTO sd_sales_invoice_line (company_id, sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, warehouse_id,
                                                           location_id, lot_id, tax_code_id, created_by, updated_by)
                        SELECT co.id, d.id, 1, i.id, 3, 2, 6, k.warehouse_id, k.location_id, lt.id, k.tax_id, 't', 't' FROM co, d, i, k, lt),
                 cm AS (INSERT INTO sd_sales_invoice (company_id, dn_no, type, status, customer_id, dn_dt, warehouse_id, currency_code,
                                                      exchange_rate, business_place_id, tot_dn_amt, bal_amt, created_by, updated_by)
                        SELECT co.id, 'ISO-API-CM', 'CM', 'OP', c.id, @Day, k.warehouse_id, 'USD', 1, k.place_id, -4, -4, 't', 't'
                        FROM co, c, k RETURNING id),
                 cml AS (INSERT INTO sd_sales_invoice_line (company_id, sales_invoice_id, seq, item_id, dn_qty, dn_prc, dn_amt, warehouse_id,
                                                            location_id, lot_id, tax_code_id, restock, created_by, updated_by)
                         SELECT co.id, cm.id, 1, i.id, -2, 2, -4, k.warehouse_id, k.location_id, lt.id, k.tax_id, false, 't', 't'
                         FROM co, cm, i, k, lt),
                 s AS (INSERT INTO sd_shipment (company_id, ship_no, status, billing_flow, customer_id, sales_order_id, ship_dt, warehouse_id,
                                                currency_code, exchange_rate, business_place_id, created_by, updated_by)
                       SELECT co.id, 'ISO-API-SH', 'OP', 'SHIP_THEN_BILL', c.id, o.id, @Day, k.warehouse_id, 'USD', 1, k.place_id, 't', 't'
                       FROM co, c, o, k RETURNING id),
                 sl AS (INSERT INTO sd_shipment_line (company_id, shipment_id, seq, item_id, warehouse_id, location_id, lot_id, ship_qty,
                                                      ship_prc, tax_code_id, sales_order_line_id, created_by, updated_by)
                        SELECT co.id, s.id, 1, i.id, k.warehouse_id, k.location_id, lt.id, 2, 2, k.tax_id, ol.id, 't', 't'
                        FROM co, s, i, k, lt, ol),
                 pa AS (INSERT INTO mm_pallet (company_id, pallet_no, item_id, lot_id, warehouse_id, location_id, qty, created_by, updated_by)
                        SELECT co.id, 'ISO-API-PL', i.id, lt.id, k.warehouse_id, k.location_id, 4, 't', 't' FROM co, i, lt, k RETURNING id),
                 st AS (INSERT INTO mm_stock_transfer (company_id, transfer_no, transfer_dt, from_warehouse_id, to_warehouse_id,
                                                       created_by, updated_by)
                        SELECT co.id, 'ISO-API-ST', @Day, k.warehouse_id, w2.id, 't', 't' FROM co, k, w2 RETURNING id),
                 stl AS (INSERT INTO mm_stock_transfer_line (company_id, stock_transfer_id, seq, item_id, qty, prc, amt, lot_id,
                                                             from_location_id, to_location_id, created_by, updated_by)
                         SELECT co.id, st.id, 1, i.id, 1, 2, 2, lt.id, k.location_id, w2.location_id, 't', 't' FROM co, st, i, lt, k, w2),
                 sc AS (INSERT INTO mm_stock_count (company_id, ct_no, ct_dt, warehouse_id, created_by, updated_by)
                        SELECT co.id, 'ISO-API-CT', @Day, k.warehouse_id, 't', 't' FROM co, k RETURNING id),
                 scl AS (INSERT INTO mm_stock_count_line (company_id, stock_count_id, seq, item_id, location_id, lot_id, old_qty, old_amt,
                                                          new_qty, new_amt, dif_qty, dif_amt, prc, created_by, updated_by)
                         SELECT co.id, sc.id, 1, i.id, k.location_id, lt.id, 1, 2, 1, 2, 0, 0, 2, 't', 't' FROM co, sc, i, lt, k),
                 a AS (INSERT INTO mm_assembly (company_id, assembly_no, assembly_kind, assembly_dt, set_item_id, qty, warehouse_id, location_id,
                                                created_by, updated_by)
                       SELECT co.id, 'ISO-API-AS', 'ASSEMBLE', @Day, i.id, 1, k.warehouse_id, k.location_id, 't', 't' FROM co, i, k RETURNING id)
            SELECT (SELECT id FROM u) AS "user", (SELECT role_id FROM u) AS role, (SELECT place_id FROM k) AS business_place,
                   (SELECT id FROM i) AS item, (SELECT id FROM ta) AS tax_area, (SELECT id FROM v) AS vendor,
                   (SELECT id FROM p) AS purchase_order, (SELECT id FROM g) AS goods_receipt, (SELECT id FROM si) AS supplier_invoice,
                   (SELECT id FROM c) AS customer, (SELECT id FROM o) AS sales_order, (SELECT id FROM s) AS shipment,
                   (SELECT id FROM d) AS sales_invoice, (SELECT id FROM pa) AS pallet, (SELECT id FROM st) AS stock_transfer,
                   (SELECT id FROM a) AS assembly, (SELECT id FROM ap) AS ap_payment, (SELECT id FROM cr) AS ar_receipt, (SELECT id FROM cm) AS credit_memo,
                   (SELECT id FROM sc) AS stock_count
            """,
            new { Day });
}
