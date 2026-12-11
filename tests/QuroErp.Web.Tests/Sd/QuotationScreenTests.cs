using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.FieldPolicies;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Contracts.Sd.Quotations;
using QuroErp.Contracts.Sd.SalesOrders;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.Tax;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Sd.Quotations;
using QuroErp.Web.Sd.SalesOrders;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Quotation screen /sd/quotation (SD-UC-053, TASK-SD-068) against a fake API. The company is US (base USD).</summary>
public class QuotationScreenTests : BunitContext
{
    private const string Screen = "quotation";
    private readonly FakeQuotationApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public QuotationScreenTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("ko");
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddWebLocalization();
        Services.AddCompanyTime();
        Services.AddSingleton<IQuroConfirm>(_confirm);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<AccessTokenStore>();
        Services.AddScoped<AccessTokenProvider>();
        Services.AddHttpClient<AuthApiClient>(http => http.BaseAddress = new Uri("http://api.test"));
        Services.AddHttpClient<QuotationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<SalesOrderApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ExchangeRateApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<TaxCodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<FieldPolicyCache>();
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UT-653"), Trait("Rule", "SD-BR-653")]
    public void New_IsDatedToday_ValidFor30Days_InTheBaseCurrency()
    {
        var page = RenderAs("admin");
        var today = DateOnly.FromDateTime(DateTime.Today);

        page.Find("[data-testid=quotation-doc-no]").TextContent.Should().Be("새 문서");
        page.FindAll("[data-testid=quotation-status-chip]").Should().BeEmpty();
        Frame(page).Header.Should().BeEquivalentTo(new
        {
            QuotationDt = (DateOnly?)today,
            ValidTo = (DateOnly?)today.AddDays(30),
            CurrencyCode = "USD",
            ExchangeRate = (decimal?)1m,
        });
        Enabled(page).Should().BeEquivalentTo("search", "new", "save", "add-row");
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("거래처를 먼저 선택하세요.");
    }

    [Fact, Trait("Id", "SD-UT-653"), Trait("Rule", "SD-BR-653")]
    public void ChangingTheQuotationDate_MovesTheValidToDefault()
    {
        var page = RenderAs("admin");

        page.Field("quotation-header-quotation-dt").Change("2026-12-01");

        page.WaitForAssertion(() => Frame(page).Header.ValidTo.Should().Be(new DateOnly(2026, 12, 31)));
    }

    [Fact, Trait("Id", "SD-UT-651"), Trait("Rule", "SD-BR-651"), Trait("Rule", "SD-BR-401"), Trait("Rule", "SD-BR-405")]
    public async Task PickingACustomerAndAnItem_FillsTheDefaults_AndSavePostsTheQuotation()
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => Frame(page).Header.CustomerId.Should().Be(801));
        Frame(page).Header.Should().BeEquivalentTo(new { ShipName = "ACME DOCK", ShipZipCode = "90001", DcStatus = "D10", TaxCode = "ST10" });
        var lines = Lines(page);

        Button(page, "add-row").Click();
        (await lines.EditAsync(0, "itemCd", "bolt")).Should().BeTrue();

        var key = lines.KeyOf(0);
        page.WaitForAssertion(() => Frame(page).Lines.GetItem(key).Prc.Should().Be(9.5m));
        var line = Frame(page).Lines.GetItem(key);
        (line.ItemId, line.Qty, line.DcCd, line.DcRate, line.TaxCode, line.Amt, line.TaxAmt)
            .Should().Be((11L, 1m, "D10", -10m, "ST10", 8.55m, 0.86m));

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        (request.CustomerId, request.ValidTo, request.ShipZipCode, request.UpdatedAt)
            .Should().Be((801L, (DateOnly?)DateOnly.FromDateTime(DateTime.Today).AddDays(30), "90001", (DateTimeOffset?)null));
        request.Lines.Select(l => (l.Id, l.ItemId, l.Qty, l.Prc, l.DcCd, l.TaxCodeId))
            .Should().Equal(((long?)null, 11L, (decimal?)1m, (decimal?)9.5m, "D10", (long?)1));
        page.WaitForAssertion(() => page.Find("[data-testid=quotation-doc-no]").TextContent.Should().Be("QT2611000001"));
    }

    [Theory, Trait("Id", "SD-UT-654"), Trait("Rule", "SD-BR-654"), Trait("Rule", "SD-BR-655"), Trait("Rule", "SD-BR-656")]
    [InlineData("OP", "neutral", "진행", "save,mark-lost,add-row,mark-delete,delete,pdf")]
    [InlineData("EX", "warn", "만료", "save,mark-lost,add-row,mark-delete,delete,pdf")]
    [InlineData("LO", "danger", "실주", "reopen,pdf")]
    [InlineData("CV", "ok", "전환 완료", "pdf")]
    public void Status_SetsTheChipAndTheEnabledButtons(string status, string chip, string text, string enabled)
    {
        _api.Quotation = Quotation(status);

        var page = Open();

        page.Find("[data-testid=quotation-status-chip] .quro-chip").ClassList.Should().Contain($"quro-chip-{chip}");
        page.Find("[data-testid=quotation-status-chip]").TextContent.Should().Contain(text);
        Enabled(page).Except(["search", "new"]).Should().BeEquivalentTo(enabled.Split(','));
        page.FindAll("[data-testid=quotation-toolbar-mark-lost], [data-testid=quotation-toolbar-reopen]")
            .Should().HaveCount(2, "blocked commands are disabled, never hidden");
    }

    [Fact, Trait("Id", "SD-UT-656"), Trait("Rule", "SD-BR-656"), Trait("Rule", "SD-BR-658")]
    public async Task AConvertedLine_KeepsItsItem_CannotBeRemoved_AndLocksTheCustomer()
    {
        _api.Quotation = Quotation(converted: 4m);

        var page = Open();
        var lines = Lines(page);

        lines.Text(0, "convertedQty").Should().Be("4.00");
        (await lines.EditAsync(0, "itemCd", "PANEL")).Should().BeFalse();
        (await lines.EditAsync(0, "qty", "12")).Should().BeTrue();
        lines.Select(0);
        Button(page, "mark-delete").HasAttribute("disabled").Should().BeTrue();
        page.Field("quotation-header-customer-name").IsReadOnly.Should().BeTrue();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("a quotation with converted lines is not deleted");
    }

    [Fact, Trait("Rule", "SD-BR-656")]
    public async Task AQtyBelowTheConvertedQty_IsMarkedAtOnce()
    {
        _api.Quotation = Quotation(converted: 4m);
        var page = Open();
        var lines = Lines(page);

        await lines.EditAsync(0, "qty", "3");

        Frame(page).Lines.GetCellMark(lines.KeyOf(0), "qty").Should().NotBeNull();
    }

    [Fact, Trait("Id", "SD-UT-655"), Trait("Rule", "SD-BR-655")]
    public void MarkLost_AsksForTheReason_AndSendsIt()
    {
        var page = Open();

        Button(page, "mark-lost").Click();
        page.WaitForElement("[data-testid=quotation-lost]");
        page.Find("[data-testid=quotation-lost-ok]").Click();
        page.Find("[data-testid=quotation-lost-message]").TextContent.Should().Contain("실주 사유");
        _api.Lost.Should().BeEmpty();

        page.Field("quotation-lost-reason").Change("Price too high");
        page.Find("[data-testid=quotation-lost-ok]").Click();

        page.WaitForAssertion(() => _api.Lost.Should().ContainSingle());
        _api.Lost[0].Should().Be(new MarkQuotationLostRequest("Price too high", AuditTimes.Updated));
        page.WaitForAssertion(() => page.Find("[data-testid=quotation-status-chip]").TextContent.Should().Contain("실주"));
        page.Field("quotation-header-lost-reason").Value.Should().Be("Price too high");
    }

    [Fact, Trait("Id", "SD-UT-655"), Trait("Rule", "SD-BR-655")]
    public void Reopen_AsksFirst_AndTakesTheQuotationBackToOpen()
    {
        _api.Quotation = Quotation("LO");
        var page = Open();
        _confirm.Answer = true;

        Button(page, "reopen").Click();

        page.WaitForAssertion(() => _api.Reopened.Should().Be(1));
        _confirm.Questions.Should().ContainSingle();
        page.WaitForAssertion(() => page.Find("[data-testid=quotation-status-chip]").TextContent.Should().Contain("진행"));
    }

    [Fact, Trait("Rule", "BC-BR-214")]
    public void WithoutFullAccess_EveryCommandThatChangesIsDisabled()
    {
        _api.Quotation = Quotation();

        var page = RenderAs("viewer", "QT2611000001");
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));

        Enabled(page).Except(["search", "new"]).Should().BeEquivalentTo("pdf");
    }

    [Fact, Trait("Id", "BC-UT-544"), Trait("Rule", "BC-BR-544"), Trait("Rule", "BC-BR-549")]
    public async Task AVatIncludedQuotation_PreviewsTheVatInsideTheLineAmount()
    {
        _api.Quotation = Quotation() with { TaxIncluded = true };
        var page = Open();
        var lines = Lines(page);

        (await lines.EditAsync(0, "qty", "11")).Should().BeTrue();

        // 11 x 100 less 10% = 990, of which 990 x 10 / 110 is VAT
        var line = Frame(page).Lines.GetItem(lines.KeyOf(0));
        (line.Amt, line.TaxAmt).Should().Be((990m, 90m));
    }

    [Theory, Trait("Id", "BC-UT-550"), Trait("Id", "BC-UT-552"), Trait("Rule", "BC-BR-549"), Trait("Rule", "BC-BR-550"), Trait("Rule", "BC-BR-552")]
    [InlineData("KR", true, "true")]
    [InlineData("KR", false, null)]
    [InlineData("US", true, null)]
    public async Task ANewQuotation_StartsWithTheCompanyDefault_AndAsksForPricesWithIt(string country, bool companyDefault, string? sent)
    {
        _api.Company = UsCompany with { CountryCode = country, TaxIncludedDefault = companyDefault };
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => Frame(page).Header.CustomerId.Should().Be(801));

        Button(page, "add-row").Click();
        await Lines(page).EditAsync(0, "itemCd", "bolt");

        page.WaitForAssertion(() => Frame(page).Lines.GetItem(Lines(page).KeyOf(0)).Prc.Should().Be(9.5m));
        Frame(page).Header.TaxIncluded.Should().Be(sent == "true");
        _api.LineDefaultsTaxIncluded.Should().Be(sent);
    }

    [Fact]
    public void English_ShowsTheEnglishLabels()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=quotation-title] h1").TextContent.Should().Be("Quotation");
        Button(page, "mark-lost").TextContent.Should().Be("Mark lost");
        page.Find("[data-testid=quotation-status-chip]").TextContent.Should().Contain("Open");
    }

    private IRenderedComponent<Quotation> RenderAs(string role, string? quotationNo = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<Quotation>(p => p.Add(x => x.QuotationNo, quotationNo));
        page.WaitForElement("[data-testid=quotation-header-customer-name]");
        return page;
    }

    private IRenderedComponent<Quotation> Open()
    {
        var page = RenderAs("admin", "QT2611000001");
        page.WaitForAssertion(() => page.Find("[data-testid=quotation-doc-no]").TextContent.Should().Be("QT2611000001"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        return page;
    }

    private static void PickCustomer(IRenderedComponent<Quotation> page)
    {
        page.Find("[data-testid=quotation-header-customer-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("quotation-customer-lookup").Should().NotBeEmpty());
        page.PickLookupRow<CustomerDto, Quotation>("quotation-customer-lookup", 0);
    }

    private static DataGridPage<QuotationLine> Lines(IRenderedComponent<Quotation> page) =>
        page.DataGrid<QuotationLine, Quotation>("quotation-line");

    private static QuroHeaderDetail<QuotationHeader, QuotationLine> Frame(IRenderedComponent<Quotation> page) =>
        page.FindComponent<QuroHeaderDetail<QuotationHeader, QuotationLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<Quotation> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static IReadOnlyList<string> Enabled(IRenderedComponent<Quotation> page) =>
        [.. page.FindAll("[role=toolbar] button:not([disabled])")
            .Select(b => b.GetAttribute("data-testid")!.Replace($"{Screen}-toolbar-", "").Replace($"{Screen}-line-", ""))
            .Where(b => b != "show-all-fields")];

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    private static readonly LocalizationDto UsCompany = new("US", "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
        [new CurrencyDto("USD", "US Dollar", 2, "US"), new CurrencyDto("EUR", "Euro", 2, "DE")],
        [new CountryDecimalDto("US", "SD", 2)],
        [new DecimalSettingDto("SD", 2, "HALF_UP")]);

    private static QuotationDto Quotation(string status = "OP", decimal converted = 0m, string? lostReason = null) => new(
        Id: 501, QuotationNo: "QT2611000001", Status: status, CustomerId: 801, CustomerName: "ACME", QuotationDt: new DateOnly(2026, 11, 2),
        ValidTo: new DateOnly(2026, 12, 2), CurrencyCode: "USD", ExchangeRate: 1m, TaxIncluded: false, LostReason: lostReason,
        ShipName: "ACME DOCK", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA", ShipZipCode: "90001",
        ShipCountry: "USA", ShipPhone: null, Remarks: "Spring promotion", DcStatus: "D10", SupplyAmt: 900m, TaxAmt: 90m, TotAmt: 990m,
        TotBaseAmt: 990m, HasConvertedLines: converted > 0 || status == "CV",
        Lines: [new QuotationLineDto(8001, 1, 11, "BOLT", "Hex Bolt", "EA", 10m, 100m, 900m, "D10", -10m, 12m, 1, 900m, 90m,
            status == "CV" ? 10m : converted, status == "CV" ? 0m : 10m - converted)],
        UpdatedAt: AuditTimes.Updated, CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedBy: "kim");

    /// <summary>Quotation, sales order (line defaults, discount codes), customer, item, localization, tax code and code API.</summary>
    private sealed class FakeQuotationApi : HttpMessageHandler
    {
        private static readonly CustomerDto Acme = new(
            Id: 801, CName: "ACME", ShipName: "ACME DOCK", Contact: "Kim", Contact2: null, Phone1: "555-0100", Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: "KIM", PriceLevel: "ACME", FreightCharge: "N", BalAmt: 70.5m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", Addr2: null, City: "Springfield", State: "CA",
            Country: "USA", ZipCode: "90001", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA",
            ShipCountry: "USA", ShipZipCode: "90001", ShipPhone: null, ShipFax: null, CreditLimit: 1000m, DcStatus: "D10",
            StartDt: new DateOnly(2026, 1, 5), BillingFlow: "SHIP_THEN_BILL", CurrencyCode: null, TaxCodeId: 1,
            TaxCode: "ST10", TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Hex Bolt", "EA", 12m),
            Item(12, "PANEL", "Panel", "EA", 25m),
        ];

        public List<SaveQuotationRequest> Saved { get; } = [];

        public List<MarkQuotationLostRequest> Lost { get; } = [];

        public int Reopened { get; private set; }

        public LocalizationDto Company { get; set; } = UsCompany;

        public string? LineDefaultsTaxIncluded { get; private set; }

        public QuotationDto Quotation { get; set; } = QuotationScreenTests.Quotation();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(Codes(path["/api/codes/".Length..]));
            }
            if (path.StartsWith("/" + FieldPolicyRoutes.Base, StringComparison.Ordinal))
            {
                return Json(new List<FieldPolicyDto>());
            }
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(Company);
                case "/api/sd/customers/801":
                    return Json(Acme);
                case "/api/sd/customers":
                    return Json(new CustomerListDto([Acme], 1));
                case "/" + TaxCodeRoutes.Base:
                    return Json(new List<TaxCodeDto>
                    {
                        new(1, "ST10", "Sales tax 10%", new Dictionary<string, string>(), "SALES_TAX", 10m, null, null, true, true, AuditTimes.Updated),
                        new(2, "NONE", "Exempt", new Dictionary<string, string>(), "NONE", 0m, null, null, true, false, AuditTimes.Updated),
                    });
                case "/api/sd/sales-orders/discount-rates":
                    return Json(new List<SalesOrderDiscountRateDto> { new("D10", -10m), new("D5", -5m) });
                case "/" + ItemRoutes.Base:
                    var code = query["itemCd"];
                    var name = query["itemName"];
                    return Json(new ItemListDto([.. Items.Where(i =>
                        (string.IsNullOrEmpty(code) || i.ItemCd.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                        && (string.IsNullOrEmpty(name) || (i.ItemName ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)))], Items.Length));
                case "/api/sd/sales-orders/line-defaults":
                    LineDefaultsTaxIncluded = query["taxIncluded"];
                    var item = Items.First(i => i.ItemCd.Equals(query["itemCd"], StringComparison.OrdinalIgnoreCase));
                    return Json(new SalesOrderLineDefaultsDto(item.Id, item.ItemCd, item.ItemName, item.Unit, 1m, 9.5m, item.SoUsdPrc, "D10", -10m, 1, null));
                case "/api/sd/quotations" when request.Method == HttpMethod.Get:
                    return Json(new List<QuotationSummaryDto>
                    {
                        new(Quotation.Id, Quotation.QuotationNo, Quotation.Status, Quotation.QuotationDt, Quotation.ValidTo, Quotation.CustomerId,
                            Quotation.CustomerName, Quotation.CurrencyCode, Quotation.TotAmt),
                    });
                case "/api/sd/quotations" when request.Method == HttpMethod.Post:
                case "/api/sd/quotations/501" when request.Method == HttpMethod.Put:
                    var saved = (await request.Content!.ReadFromJsonAsync<SaveQuotationRequest>(cancellationToken))!;
                    Saved.Add(saved);
                    return Json(Quotation with
                    {
                        Lines = [.. saved.Lines.Select((l, i) => new QuotationLineDto(
                            l.Id ?? 8100 + i, i + 1, l.ItemId, Items.First(x => x.Id == l.ItemId).ItemCd, l.ItemName, "EA", l.Qty ?? 1, l.Prc ?? 0,
                            0m, l.DcCd, 0m, null, l.TaxCodeId ?? 1, 0m, 0m, 0m, l.Qty ?? 1))],
                    });
                case "/api/sd/quotations/501/lost":
                    var lost = (await request.Content!.ReadFromJsonAsync<MarkQuotationLostRequest>(cancellationToken))!;
                    Lost.Add(lost);
                    Quotation = Quotation with { Status = "LO", LostReason = lost.Reason };
                    return Json(Quotation);
                case "/api/sd/quotations/501/reopen":
                    Reopened++;
                    Quotation = Quotation with { Status = "OP", LostReason = null };
                    return Json(Quotation);
                case "/api/sd/quotations/501":
                    return Json(Quotation);
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static IReadOnlyList<CodeItemDto> Codes(string major) => major switch
        {
            "STATE" => [new("CA", "California"), new("NY", "New York")],
            "DISCOUNT_STATUS" => [new("D10", "10%"), new("D5", "5%")],
            _ => [],
        };

        private static ItemDto Item(long id, string code, string name, string unit, decimal salesPrice) => new(
            id, code, name, null, null, "INVENTORY", unit, null, "Y", 0m, salesPrice, null, null, 0m, null, null, null, null, null, null, true,
            "TAXABLE", "", 0m, 0m, 0m, AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
