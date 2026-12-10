using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Quro.Grid.Data;
using QuroErp.Contracts.Bc.FieldPolicies;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Bc.Tax;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Sd.CreditMemos;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Codes;
using QuroErp.Web.Bc.Items;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Bc.Tax;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.CreditMemos;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>Credit Memo screen /sd/credit-memo (SD-UC-004, TASK-SD-008) against a fake API. The company is US (base USD).</summary>
public class CreditMemoScreenTests : BunitContext
{
    private const string Screen = "credit-memo";
    private readonly FakeCreditMemoApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public CreditMemoScreenTests()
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
        Services.AddHttpClient<CreditMemoApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ItemApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<TaxCodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<FieldPolicyApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddScoped<FieldPolicyCache>();
        _auth = AddAuthorization();
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UC-004-T01")]
    public void New_IsDatedToday_InTheBaseCurrency_WithDeleteAndTheTaxInvoiceDisabled()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=credit-memo-doc-no]").TextContent.Should().Be("새 문서");
        Frame(page).Header.DnDt.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        page.Field("credit-memo-header-currency-code").Value.Should().Be("USD");
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("a blocked command is disabled, not hidden");
        Button(page, "tax-invoice").HasAttribute("disabled").Should().BeTrue();
        page.FindAll("[data-testid^=credit-memo-header-reason-]").Should().HaveCount(8);
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("거래처를 먼저 선택하세요.");
    }

    [Fact, Trait("Id", "SD-UC-004-T01"), Trait("Rule", "SD-BR-231")]
    public void PickedCustomer_FillsTheAddressCurrencyAndRep()
    {
        var page = RenderAs("admin");

        PickCustomer(page);

        page.WaitForAssertion(() => Frame(page).Header.CustomerId.Should().Be(801));
        var header = Frame(page).Header;
        (header.Addr1, header.City, header.State, header.Country, header.ZipCode, header.CurrencyCode, header.Rep)
            .Should().Be(("1 Main St", "Springfield", "CA", "USA", "90001", "USD", "KIM"));
        page.Field("credit-memo-header-addr1").IsReadOnly.Should().BeTrue("the address is the customer's, shown only");
    }

    [Fact, Trait("Id", "SD-UT-207"), Trait("Rule", "SD-BR-207")]
    public async Task ItemLookup_OffersInventoryAndServiceItems_ButNotAKit()
    {
        var page = RenderAs("admin");
        var frame = Frame(page);

        var items = await page.InvokeAsync(() => frame.Lookup!(new LookupQuery("sdCmItem", null)));

        items.Select(r => r["itemCd"]).Should().Equal("BOLT", "FREIGHT");
    }

    [Fact, Trait("Id", "SD-UC-004-T01"), Trait("Rule", "SD-BR-201"), Trait("Rule", "SD-BR-208")]
    public async Task Save_SendsPositiveLinesTheReasonsAndTheRep_AndShowsTheNumber()
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => Frame(page).Header.CustomerId.Should().Be(801));
        page.Find("[data-testid=credit-memo-header-reason-02]").Change(true);

        Button(page, "add-row").Click();
        (await Lines(page).EditAsync(0, "itemCd", "bolt")).Should().BeTrue();
        (await Lines(page).EditAsync(0, "dnQty", "2")).Should().BeTrue();
        (await Lines(page).EditAsync(0, "dnPrc", "10")).Should().BeTrue();
        var line = Frame(page).Lines.GetItem(Lines(page).KeyOf(0));
        (line.ItemId, line.ItemName, line.StdPrc, line.DnAmt).Should().Be(((long?)11L, "Hex Bolt", (decimal?)12m, (decimal?)20m));
        page.Find("[data-testid=credit-memo-totals-bal-amt]").TextContent.Should().Contain("20.00");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        (request.CustomerId, request.Rep, request.UpdatedAt).Should().Be((801L, "KIM", (DateTimeOffset?)null));
        request.Reasons.Should().Equal(false, true, false, false, false, false, false, false);
        request.Lines.Select(l => (l.Id, l.ItemId, l.DnQty, l.DnPrc, l.TaxCodeId))
            .Should().Equal(((long?)null, 11L, 2m, 10m, (long?)null));
        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-doc-no]").TextContent.Should().Be("CM2611000001"));
    }

    [Theory, Trait("Id", "SD-UT-201"), Trait("Id", "SD-UT-202"), Trait("Rule", "SD-BR-201"), Trait("Rule", "SD-BR-202")]
    [InlineData("0", "10", "1번 줄: 수량은 0보다 커야 합니다.")]
    [InlineData("2", "0", "1번 줄: 단가는 0일 수 없습니다.")]
    public async Task Save_QtyNotAboveZeroOrPriceZero_IsStoppedOnTheScreen(string qty, string price, string message)
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => Frame(page).Header.CustomerId.Should().Be(801));
        Button(page, "add-row").Click();
        (await Lines(page).EditAsync(0, "itemCd", "bolt")).Should().BeTrue();
        (await Lines(page).EditAsync(0, "dnQty", qty)).Should().BeTrue();
        (await Lines(page).EditAsync(0, "dnPrc", price)).Should().BeTrue();

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-message]").TextContent.Should().Be(message));
        _api.Saved.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-004-T02"), Trait("Rule", "SD-BR-201"), Trait("Rule", "SD-BR-208")]
    public void Open_ShowsThePositiveStoredValues_TheReasons_AndTheCustomerLocked()
    {
        _api.Memo = Memo();

        var page = Open();

        Lines(page).Column("dnQty").Should().Equal("2.00", "1.00");
        page.Find("[data-testid=credit-memo-header-reason-02]").HasAttribute("checked").Should().BeTrue();
        page.Find("[data-testid=credit-memo-header-reason-01]").HasAttribute("checked").Should().BeFalse();
        page.Find("[data-testid=credit-memo-totals-bal-amt]").TextContent.Should().Contain("55.00");
        page.Field("credit-memo-header-customer-name").IsReadOnly.Should().BeTrue("SD-BR-212");
        page.Find("[data-testid=credit-memo-header-customer-lookup]").HasAttribute("disabled").Should().BeTrue();
        Enabled(page).Except(["search", "new"]).Should().Contain(["save", "delete", "pdf"]);
    }

    [Fact, Trait("Id", "SD-UC-004-T02"), Trait("Id", "SD-UT-211"), Trait("Rule", "SD-BR-211")]
    public async Task SavedLine_KeepsItsItem_ButItsQtyChanges_AndTheSaveSendsItsId()
    {
        _api.Memo = Memo();
        var page = Open();
        var lines = Lines(page);

        (await lines.EditAsync(0, "itemCd", "FREIGHT")).Should().BeFalse("a saved line keeps its item");
        (await lines.EditAsync(0, "dnQty", "3")).Should().BeTrue();
        Frame(page).Lines.GetItem(lines.KeyOf(0)).DnAmt.Should().Be(30m);

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        request.UpdatedAt.Should().Be(AuditTimes.Updated);
        request.Lines.Select(l => (l.Id, l.ItemId, l.DnQty, l.DnPrc)).Should().Equal(((long?)9301L, 11L, 3m, 10m), ((long?)9302L, 13L, 1m, 30m));
    }

    [Theory, Trait("Id", "SD-UT-203"), Trait("Rule", "SD-BR-203"), Trait("Rule", "SD-BR-558")]
    [InlineData(true, false, "송장에 적용된 Credit Memo는 고치거나 지울 수 없습니다.")]
    [InlineData(false, true, "송장 DN0000003의 매출 반품·미출하 취소가 만든 Credit Memo여서 이 화면에서 고치거나 지울 수 없습니다.")]
    public void AppliedOrMadeByADocument_IsReadOnly_WithTheReason(bool applied, bool madeByDocument, string hint)
    {
        _api.Memo = Memo() with
        {
            Status = applied ? "PA" : "OP",
            BalAmt = applied ? 20m : 55m,
            Applied = applied,
            MadeByDocument = madeByDocument,
            OriginalDnNo = madeByDocument ? "DN0000003" : null,
        };

        var page = Open();

        page.Find("[data-testid=credit-memo-header-locked]").TextContent.Should().Be(hint);
        Enabled(page).Except(["search", "new"]).Should().BeEquivalentTo("pdf");
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue("a blocked command is disabled, not hidden");
        page.FindAll("[data-testid=credit-memo-header-original-dn-no]").Should().HaveCount(madeByDocument ? 1 : 0);
    }

    [Fact, Trait("Id", "SD-UT-214"), Trait("Rule", "SD-BR-214")]
    public void AMigratedCreditMemoThatTookStockBack_IsReadOnly_WithTheReason()
    {
        _api.Memo = Memo() with { Restocked = true };

        var page = Open();

        page.Find("[data-testid=credit-memo-header-locked]").TextContent
            .Should().Be("재고를 반입한 이관 Credit Memo는 읽기 전용이어서 고치거나 지울 수 없습니다.");
        Enabled(page).Except(["search", "new"]).Should().BeEquivalentTo("pdf");
        page.Field("credit-memo-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Theory]
    [InlineData("acm", null, "acm")]
    [InlineData("cm2611", "cm2611", null)]
    [InlineData("", null, null)]
    public async Task Find_SendsTheNumberOrTheCustomerName_ToTheApi(string keyword, string? dnNo, string? customerName)
    {
        _api.Memo = Memo();
        var page = RenderAs("admin");

        var found = await page.InvokeAsync(() => Frame(page).Find(keyword));

        found.Should().ContainSingle().Which.DnNo.Should().Be("CM2611000001");
        var query = System.Web.HttpUtility.ParseQueryString(
            _api.Requests.Last(r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath == "/api/sd/credit-memos").RequestUri!.Query);
        (query["dnNo"], query["customerName"]).Should().Be((dnNo, customerName));
    }

    [Fact, Trait("Id", "SD-UC-004-T02")]
    public void Delete_AsksFirst_ThenDeletesWithTheTimestamp()
    {
        _api.Memo = Memo();
        var page = Open();

        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle().Which.Should().Be(AuditTimes.Updated));
        _confirm.Questions.Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UC-004-T04")]
    public void SaveAfterSomeoneElseSaved_Shows409Message()
    {
        _api.Memo = Memo();
        var page = Open();
        page.Field("credit-memo-header-remarks").Change("Late");
        _api.SaveProblem = """{"status":409,"code":"Common-E-004"}""";

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-message]").TextContent
            .Should().Be("다른 사용자가 먼저 수정했습니다. 다시 조회한 뒤 저장하세요."));
    }

    [Fact, Trait("Id", "SD-UT-208")]
    public void Print_DownloadsTheCreditMemo()
    {
        _api.Memo = Memo();
        var page = Open();

        Button(page, "pdf").Click();

        page.WaitForAssertion(() => JSInterop.Invocations.Select(i => i.Identifier).Should().Contain("quroDownload"));
        _api.Requests.Should().Contain(r => r.RequestUri!.AbsolutePath == "/api/sd/credit-memos/901/print/credit-memo.pdf");
    }

    [Theory, Trait("Id", "SD-UT-232"), Trait("Rule", "SD-BR-232")]
    [InlineData("KR", false)]
    [InlineData("US", true)]
    public void AmendedTaxInvoice_IsForAKoreanCompany(string country, bool disabled)
    {
        _api.Country = country;
        _api.Memo = Memo();
        var page = Open();

        Button(page, "tax-invoice").HasAttribute("disabled").Should().Be(disabled);
        if (!disabled)
        {
            Button(page, "tax-invoice").Click();
            page.WaitForAssertion(() => _api.Requests.Should().Contain(r => r.RequestUri!.AbsolutePath == "/api/sd/credit-memos/901/print/tax-invoice.pdf"));
        }
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFindAndPrint()
    {
        _api.Memo = Memo();
        var page = Open("user");

        Enabled(page).Except(["search", "new"]).Should().BeEquivalentTo("pdf");
        page.Find("[data-testid=credit-memo-header-reason-01]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UC-004-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");
        _api.Memo = Memo();

        var page = Open();

        page.Find("[data-testid=credit-memo-title] h1").TextContent.Should().Be("Credit Memo");
        Button(page, "tax-invoice").TextContent.Should().Be("Amended Tax Invoice");
        Lines(page).Headers.Select(h => h.Title).Should().Contain(["Item Code", "Qty", "Unit Price", "Amount", "Std Price", "Tax Code"]);
        page.Find("[data-testid=credit-memo-header-reasons] legend").TextContent.Should().Be("Credit Memo Reasons");
        page.Find("[data-testid=credit-memo-status-chip]").TextContent.Should().Contain("Open");
    }

    private IRenderedComponent<CreditMemo> RenderAs(string role, string? dnNo = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<CreditMemo>(p => p.Add(x => x.DnNo, dnNo));
        page.WaitForElement("[data-testid=credit-memo-header-customer-name]");
        return page;
    }

    private IRenderedComponent<CreditMemo> Open(string role = "admin")
    {
        var page = RenderAs(role, "CM2611000001");
        page.WaitForAssertion(() => page.Find("[data-testid=credit-memo-doc-no]").TextContent.Should().Be("CM2611000001"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        return page;
    }

    private static void PickCustomer(IRenderedComponent<CreditMemo> page)
    {
        page.Find("[data-testid=credit-memo-header-customer-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("credit-memo-customer-lookup").Should().NotBeEmpty());
        page.PickLookupRow<CustomerDto, CreditMemo>("credit-memo-customer-lookup", 0);
    }

    private static DataGridPage<CreditMemoLine> Lines(IRenderedComponent<CreditMemo> page) =>
        page.DataGrid<CreditMemoLine, CreditMemo>("credit-memo-line");

    private static QuroHeaderDetail<CreditMemoHeader, CreditMemoLine> Frame(IRenderedComponent<CreditMemo> page) =>
        page.FindComponent<QuroHeaderDetail<CreditMemoHeader, CreditMemoLine>>().Instance;

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<CreditMemo> page, string action) =>
        page.Find($"[data-testid={Screen}-toolbar-{action}], [data-testid={Screen}-line-{action}]");

    private static IReadOnlyList<string> Enabled(IRenderedComponent<CreditMemo> page) =>
        [.. page.FindAll("[role=toolbar] button:not([disabled])").Select(b => b.GetAttribute("data-testid")!.Replace($"{Screen}-toolbar-", "").Replace($"{Screen}-line-", ""))
            .Where(b => b != "show-all-fields")];

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    /// <summary>An open Credit Memo of 2 bolts at 10 and 1 freight at 30 with 5 tax, reason "Price Adjustment".</summary>
    private static CreditMemoDto Memo() => new(
        901, "CM2611000001", "OP", 801, "ACME", "1 Main St", null, "Springfield", "CA", "USA", "90001", new DateOnly(2026, 11, 15), "USD", 1m,
        "KIM", "Price corrected", [false, true, false, false, false, false, false, false], 50m, 5m, 55m, 55m, 55m, false, false, null,
        [
            new CreditMemoLineDto(9301, 1, 11, "BOLT", "Hex Bolt", "EA", 2m, 10m, 20m, 12m, 1, 20m, 2m),
            new CreditMemoLineDto(9302, 2, 13, "FREIGHT", "Freight", "EA", 1m, 30m, 30m, 30m, 1, 30m, 3m),
        ],
        AuditTimes.Updated, AuditTimes.Created, "setup", "kim");

    /// <summary>Credit Memo, customer, item, localization, tax code, code and field policy API.</summary>
    private sealed class FakeCreditMemoApi : HttpMessageHandler
    {
        private static readonly CustomerDto Acme = new(
            Id: 801, CName: "ACME", ShipName: "ACME DOCK", Contact: "Kim", Contact2: null, Phone1: "555-0100", Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: "KIM", PriceLevel: "ACME", FreightCharge: "N", BalAmt: 70.5m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", Addr2: null, City: "Springfield", State: "CA",
            Country: "USA", ZipCode: "90001", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA",
            ShipCountry: "USA", ShipZipCode: "90001", ShipPhone: null, ShipFax: null, CreditLimit: 1000m, DcStatus: "A",
            StartDt: new DateOnly(2026, 1, 5), BillingFlow: "SHIP_THEN_BILL", CurrencyCode: null, TaxCodeId: 1,
            TaxCode: "ST10", TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

        private static readonly ItemDto[] Items =
        [
            Item(11, "BOLT", "Hex Bolt", "INVENTORY", 12m),
            Item(12, "KIT-1", "Bolt Kit", "KIT", 40m),
            Item(13, "FREIGHT", "Freight", "SERVICE", 30m),
        ];

        public List<HttpRequestMessage> Requests { get; } = [];

        public List<SaveCreditMemoRequest> Saved { get; } = [];

        public List<DateTimeOffset> Deleted { get; } = [];

        public CreditMemoDto? Memo { get; set; }

        public string Country { get; set; } = "US";

        /// <summary>The body of the next save's 409 error; a save without one passes.</summary>
        public string? SaveProblem { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var path = request.RequestUri!.AbsolutePath;
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            if (path.StartsWith("/api/codes/", StringComparison.Ordinal))
            {
                return Json(path.EndsWith("SALES_REP", StringComparison.Ordinal) ? [new CodeItemDto("KIM", "Kim")] : new List<CodeItemDto>());
            }
            if (path.StartsWith("/" + FieldPolicyRoutes.Base, StringComparison.Ordinal))
            {
                return Json(new List<FieldPolicyDto>());
            }
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto(Country, "USD", "en", "America/New_York", "SALES_TAX", "MM/dd/yyyy", "LINE", [],
                        [new CurrencyDto("USD", "US Dollar", 2, "US")], [new CountryDecimalDto(Country, "SD", 2)], [new DecimalSettingDto("SD", 2, "HALF_UP")]));
                case "/" + TaxCodeRoutes.Base:
                    return Json(new List<TaxCodeDto>
                    {
                        new(1, "ST10", "Sales tax 10%", new Dictionary<string, string>(), "SALES_TAX", 10m, null, null, false, true, true, AuditTimes.Updated),
                    });
                case "/api/sd/customers":
                    return Json(new CustomerListDto([Acme], 1));
                case "/api/sd/customers/801":
                    return Json(Acme);
                case "/" + ItemRoutes.Base:
                    var code = query["itemCd"];
                    var name = query["itemName"];
                    return Json(new ItemListDto([.. Items.Where(i =>
                        (string.IsNullOrEmpty(code) || i.ItemCd.StartsWith(code, StringComparison.OrdinalIgnoreCase))
                        && (string.IsNullOrEmpty(name) || (i.ItemName ?? "").Contains(name, StringComparison.OrdinalIgnoreCase)))], Items.Length));
                case "/api/sd/credit-memos" when request.Method == HttpMethod.Get:
                    return Json(Memo is null
                        ? new List<CreditMemoSummaryDto>()
                        : [new(Memo.Id, Memo.DnNo, Memo.Status, Memo.DnDt, Memo.CustomerId, Memo.CustomerName, Memo.CurrencyCode, Memo.TotDnAmt, Memo.BalAmt)]);
                case "/api/sd/credit-memos" when request.Method == HttpMethod.Post:
                case "/api/sd/credit-memos/901" when request.Method == HttpMethod.Put:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveCreditMemoRequest>(cancellationToken))!);
                    if (SaveProblem is { } problem)
                    {
                        SaveProblem = null;
                        return new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent(problem, null, "application/problem+json") };
                    }
                    var saved = Saved[^1];
                    return Json(CreditMemoScreenTests.Memo() with
                    {
                        Reasons = saved.Reasons ?? [],
                        Lines = [.. saved.Lines.Select((l, i) => new CreditMemoLineDto(
                            l.Id ?? 9400 + i, i + 1, l.ItemId, Items.First(x => x.Id == l.ItemId).ItemCd, l.ItemName, "EA", l.DnQty, l.DnPrc,
                            l.DnQty * l.DnPrc, null, l.TaxCodeId ?? 1, l.DnQty * l.DnPrc, 0m))],
                    });
                case "/api/sd/credit-memos/901" when request.Method == HttpMethod.Delete:
                    Deleted.Add(DateTimeOffset.Parse(query["updatedAt"]!, CultureInfo.InvariantCulture));
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/sd/credit-memos/901":
                    return Json(Memo);
                case "/api/sd/credit-memos/901/print/credit-memo.pdf":
                case "/api/sd/credit-memos/901/print/tax-invoice.pdf":
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("%PDF-1.7"u8.ToArray()) };
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static ItemDto Item(long id, string code, string name, string type, decimal salesPrice) => new(
            id, code, name, null, null, type, "EA", null, "Y", 0m, salesPrice, null, null, 0m, null, null, null, null, null, null, true,
            "TAXABLE", "", 0m, 0m, 0m, AuditTimes.Created, "setup", AuditTimes.Updated, "kim");

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
