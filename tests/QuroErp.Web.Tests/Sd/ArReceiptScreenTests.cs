using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using QuroErp.Contracts.Bc.Localization;
using QuroErp.Contracts.Common.Auth;
using QuroErp.Contracts.Common.Codes;
using QuroErp.Contracts.Sd.ArReceipts;
using QuroErp.Contracts.Sd.CreditApplications;
using QuroErp.Contracts.Sd.Customers;
using QuroErp.Web.Auth;
using QuroErp.Web.Bc.Localization;
using QuroErp.Web.Common;
using QuroErp.Web.Components.Pages.Sd;
using QuroErp.Web.Components.Pages.Sd.Models;
using QuroErp.Web.Components.Layout;
using QuroErp.Web.Components.Screens;
using QuroErp.Web.Sd.ArReceipts;
using QuroErp.Web.Sd.CreditApplications;
using QuroErp.Web.Sd.Customers;
using QuroErp.Web.Sd.SalesInvoices;
using QuroErp.Web.Tests.Screens;

namespace QuroErp.Web.Tests.Sd;

/// <summary>
/// AR receipt screen /sd/ar-receipt (SD-UC-029, TASK-SD-036) and its Apply Credit window (SD-UC-031, TASK-SD-040) against a fake
/// API. The company is KR (base KRW).
/// </summary>
public class ArReceiptScreenTests : BunitContext
{
    private const string Screen = "ar-receipt";
    private readonly FakeArReceiptApi _api = new();
    private readonly FakeConfirm _confirm = new();
    private readonly BunitAuthorizationContext _auth;

    public ArReceiptScreenTests()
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
        Services.AddHttpClient<ArReceiptApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CustomerApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<ExchangeRateApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<LocalizationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CodeApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<CreditApplicationApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        Services.AddHttpClient<SalesInvoiceApiClient>(Configure).ConfigurePrimaryHttpMessageHandler(() => _api);
        _auth = AddAuthorization();
        // Screens ask IScreenAccess, which reads the role from this test authorization (security.md "화면 쓰기 권한")
        Services.AddScoped<IScreenAccess, RoleScreenAccess>();
    }

    [Fact, Trait("Id", "SD-UC-029-T01"), Trait("Rule", "SD-BR-702"), Trait("Rule", "SD-BR-711")]
    public void New_IsDatedToday_AndImportAndApplyCreditWait()
    {
        var page = RenderAs("admin");

        page.Find("[data-testid=ar-receipt-doc-no]").TextContent.Should().Be("새 문서");
        Frame(page).Header.ClsDt.Should().Be(DateOnly.FromDateTime(DateTime.Today));
        Frame(page).Header.PayMethod.Should().BeNull("the payment method is picked (SD-BR-702)");
        page.Field("ar-receipt-header-exchange-rate").Value.Should().Be("1");
        page.Field("ar-receipt-header-receive-amt").Value.Should().Be("0");
        Enabled(page).Should().BeEquivalentTo("search", "new", "save");
        Button(page, "add-row").HasAttribute("disabled").Should().BeTrue("a line must receive an open invoice");
        Button(page, "import-invoices").HasAttribute("disabled").Should().BeTrue("the customer comes first");
        Button(page, "apply-credit").HasAttribute("disabled").Should().BeTrue();
        Button(page, "delete").HasAttribute("disabled").Should().BeTrue();
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("거래처를 먼저 선택하세요.");
    }

    [Fact, Trait("Id", "SD-UC-029-T01"), Trait("Rule", "SD-BR-711"), Trait("Rule", "SD-BR-721")]
    public void ImportInvoices_ReceivesTheBalanceWithNoDiscount_AndOffersOnlyInvoicesNotTaken()
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => page.Field("ar-receipt-header-exchange-rate").Value.Should().Be("1382.5"));
        page.Find(".quro-entry-lines-head").TextContent.Should().Contain("송장 불러오기로 줄을 넣으세요.");

        ImportInvoice(page, 0, 2);
        ImportInvoice(page, 0, 1);

        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        var lines = Frame(page).Lines;
        lines.RowKeys.Select(lines.GetItem).OrderBy(l => l.DnNo).Select(l => (l.SalesInvoiceId, l.BalAmt, l.ClsAmt, l.CreditAmt, l.DcAmt))
            .Should().Equal(
                ((long?)811, (decimal?)700m, (decimal?)700m, (decimal?)300m, (decimal?)0m),
                ((long?)812, (decimal?)500m, (decimal?)500m, (decimal?)0m, (decimal?)0m));
        _api.OpenInvoiceQueries.Should().AllSatisfy(q => q.Should().Contain("customerId=801").And.Contain("currencyCode=USD")
            .And.NotContain("excludeReceiptId"));
        page.Field("ar-receipt-header-currency-code").IsReadOnly.Should().BeTrue("lines fix the receipt currency (SD-BR-721)");
        page.Find("[data-testid=ar-receipt-header-customer-lookup]").HasAttribute("disabled").Should().BeTrue();

        Button(page, "import-invoices").Click();
        page.WaitForAssertion(() => page.LookupRows("ar-receipt-invoice-lookup").Should().BeEmpty("both invoices are on the receipt"));
    }

    [Fact, Trait("Id", "SD-UC-029-T13"), Trait("Rule", "SD-BR-707"), Trait("Rule", "SD-BR-708")]
    public async Task Totals_ShowTheUnappliedAmount_InDangerWhenNegative_AndSaveIsRefused()
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => page.Field("ar-receipt-header-exchange-rate").Value.Should().Be("1382.5"));
        ImportInvoice(page, 0, 2);
        ImportInvoice(page, 0, 1);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(2));
        page.Field("ar-receipt-header-receive-amt").Change("1000");

        (await Lines(page).EditAsync(0, "clsAmt", "600")).Should().BeTrue("a new line's amount can change");
        (await Lines(page).EditAsync(1, "clsAmt", "300")).Should().BeTrue();
        page.WaitForAssertion(() => Totals(page, "unapplied").TextContent.Should().Contain("100.00").And.Contain("USD"));
        Totals(page, "total").TextContent.Should().Contain("900.00");
        Totals(page, "unapplied").ClassList.Should().NotContain("quro-totals-danger");

        (await Lines(page).EditAsync(0, "clsAmt", "700")).Should().BeTrue();
        (await Lines(page).EditAsync(1, "clsAmt", "400")).Should().BeTrue();
        page.WaitForAssertion(() => Totals(page, "unapplied").TextContent.Should().Contain("-100.00"));
        Totals(page, "unapplied").ClassList.Should().Contain("quro-totals-danger", "the lines receive more than the received amount");
        Frame(page).SetHeaderValue(nameof(ArReceiptHeader.PayMethod), "CHECK");

        Button(page, "save").Click();

        page.WaitForAssertion(() => page.Find("[data-testid=ar-receipt-message]").TextContent
            .Should().Be("받은 금액 1,000.00은(는) 0 이상이고 입금 합계 1,100.00 이상이어야 합니다."));
        _api.Saved.Should().BeEmpty("the screen refuses the save before the API (SD-BR-708)");
    }

    [Fact, Trait("Id", "SD-UC-029-T07"), Trait("Rule", "SD-BR-704"), Trait("Rule", "SD-BR-707")]
    public async Task Discount_IsSummedApart_AndLeavesTheUnappliedAmount()
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => page.Field("ar-receipt-header-exchange-rate").Value.Should().Be("1382.5"));
        ImportInvoice(page, 0, 2);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        page.Field("ar-receipt-header-receive-amt").Change("700");

        (await Lines(page).EditAsync(0, "clsAmt", "690")).Should().BeTrue();
        (await Lines(page).EditAsync(0, "dcAmt", "10")).Should().BeTrue("a new line's discount can change");

        page.WaitForAssertion(() => Totals(page, "discount").TextContent.Should().Contain("10.00"));
        Totals(page, "total").TextContent.Should().Contain("690.00");
        Totals(page, "unapplied").TextContent.Should().Contain("10.00");
    }

    [Fact, Trait("Id", "SD-UC-029-T01"), Trait("Rule", "SD-BR-701"), Trait("Rule", "SD-BR-714")]
    public async Task Save_PostsTheHeaderAndLines_AndShowsTheNumber()
    {
        var page = RenderAs("admin");
        PickCustomer(page);
        page.WaitForAssertion(() => page.Field("ar-receipt-header-exchange-rate").Value.Should().Be("1382.5"));
        ImportInvoice(page, 0, 2);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        (await Lines(page).EditAsync(0, "dcAmt", "5")).Should().BeTrue();
        (await Lines(page).EditAsync(0, "clsAmt", "695")).Should().BeTrue();
        page.Field("ar-receipt-header-receive-amt").Change("695");
        page.Field("ar-receipt-header-ref-no").Change("chk-9");
        Frame(page).SetHeaderValue(nameof(ArReceiptHeader.PayMethod), "CHECK");

        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        var request = _api.Saved[0];
        (request.CustomerId, request.PayMethod, request.CurrencyCode, request.ExchangeRate, request.RefNo, request.ReceiveAmt, request.UpdatedAt)
            .Should().Be((801L, "CHECK", "USD", (decimal?)1382.5m, "CHK-9", 695m, (DateTimeOffset?)null));
        request.Lines.Select(l => (l.Id, l.SalesInvoiceId, l.ClsAmt, l.DcAmt)).Should().Equal(((long?)null, 811L, 695m, 5m));
        page.WaitForAssertion(() => page.Find("[data-testid=ar-receipt-doc-no]").TextContent.Should().Be("CR2611000001"));
        page.Field("ar-receipt-header-customer-name").IsReadOnly.Should().BeTrue("the customer is locked once saved (SD-BR-714)");
        Button(page, "apply-credit").HasAttribute("disabled").Should().BeFalse("a saved receipt applies credit (SD-UC-031)");
    }

    [Fact, Trait("Id", "SD-UC-029-T05"), Trait("Rule", "SD-BR-706"), Trait("Rule", "SD-BR-714"), Trait("Rule", "SD-BR-721")]
    public void OpenedByNumber_LocksTheCustomerCurrencyAndSavedLines_ButTheLineCanBeDeleted()
    {
        var page = Open();
        var lines = Lines(page);

        _api.Searches.Should().ContainSingle().Which.Should().Contain("clsArNo=CR2611000001");
        page.Field("ar-receipt-header-customer-name").IsReadOnly.Should().BeTrue();
        page.Find("[data-testid=ar-receipt-header-customer-lookup]").HasAttribute("disabled").Should().BeTrue();
        page.Field("ar-receipt-header-currency-code").IsReadOnly.Should().BeTrue("the receipt has saved lines");
        page.Field("ar-receipt-header-receive-amt").IsReadOnly.Should().BeFalse();
        page.Field("ar-receipt-header-remarks").IsReadOnly.Should().BeFalse();
        Totals(page, "unapplied").TextContent.Should().Contain("42.00");
        Totals(page, "discount").TextContent.Should().Contain("2.00");
        lines.Edit(0, "clsAmt", "3").Should().BeFalse("a saved line is read-only");
        lines.Edit(0, "dcAmt", "1").Should().BeFalse();
        Enabled(page).Should().Contain(["save", "delete", "import-invoices", "apply-credit"]);
        lines.Select(0);

        Button(page, "mark-delete").Click();
        Button(page, "import-invoices").Click();
        page.WaitForAssertion(() => page.LookupRows("ar-receipt-invoice-lookup").Should().HaveCount(2));
        _api.OpenInvoiceQueries[^1].Should().Contain("excludeReceiptId=901");
        page.Find("[data-testid=ar-receipt-invoice-lookup-close]").Click();
        Button(page, "save").Click();

        page.WaitForAssertion(() => _api.Saved.Should().ContainSingle());
        _api.Saved[0].Lines.Should().BeEmpty("the deleted saved line is left out (SD-BR-709)");
        _api.Saved[0].UpdatedAt.Should().Be(AuditTimes.Updated);
    }

    [Fact, Trait("Id", "SD-UC-029-T06"), Trait("Rule", "SD-BR-709")]
    public void Delete_AsksFirst_AndDeletesTheReceipt()
    {
        var page = Open();
        _confirm.Answer = true;

        Button(page, "delete").Click();

        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle().Which.Should().Contain("/api/sd/ar-receipts/901"));
        _confirm.Questions.Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UC-029-T01")]
    public void OpenedWithAnUnknownNumber_ShowsANewReceipt_AndNoDataMessage()
    {
        var page = RenderAs("admin", "CR2611999999");

        page.WaitForAssertion(() => page.Find("[data-testid=ar-receipt-message]").TextContent.Should().Be("조회된 내용이 없습니다."));
        page.Find("[data-testid=ar-receipt-doc-no]").TextContent.Should().Be("새 문서");
        _api.Searches.Should().ContainSingle().Which.Should().Contain("clsArNo=CR2611999999");
    }

    [Fact, Trait("Id", "SD-UC-029-T01")]
    public void OpenInvoice_GoesToTheSalesInvoiceOfTheCurrentLine()
    {
        var page = Open();

        Lines(page).Select(0);
        page.WaitForAssertion(() => Button(page, "open-invoice").HasAttribute("disabled").Should().BeFalse());
        Button(page, "open-invoice").Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/sd/sales-invoice/DN0000101");
    }

    [Fact, Trait("Id", "SD-UC-029-T01")]
    public void TheInvoiceNumber_IsALinkToItsInvoice_InItsPlace_ButNotOnADeletedLine()
    {
        var page = Open();
        var lines = Lines(page);

        page.WaitForAssertion(() => lines.Headers.Select(h => h.Field).Should()
            .Equal("seq", "dnDt", "dnNo", "dueDt", "totDnAmt", "balAmt", "clsAmt", "creditAmt", "dcAmt"));
        lines.Href(0, "dnNo").Should().Be("/sd/sales-invoice/DN0000101");
        lines.Text(0, "dnNo").Should().Be("DN0000101");
        lines.Href(0, "dnDt").Should().BeNull("only the invoice number is a link");

        // QuroGrid draws a line marked deleted without its link
        lines.Select(0);
        Button(page, "mark-delete").Click();
        page.WaitForAssertion(() => lines.Href(0, "dnNo").Should().BeNull());
        lines.Text(0, "dnNo").Should().Be("DN0000101");
    }

    [Fact, Trait("Id", "SD-UC-029-T01")]
    public void FollowingTheInvoiceLink_WithChangesNotSaved_AsksFirst()
    {
        var page = Open();
        var navigation = Services.GetRequiredService<NavigationManager>();
        var href = Lines(page).Href(0, "dnNo")!;
        page.Field("ar-receipt-header-remarks").Change("changed");
        var before = navigation.Uri;

        _confirm.Answer = false;
        navigation.NavigateTo(href);

        page.WaitForAssertion(() => _confirm.Questions.Should().ContainSingle());
        navigation.Uri.Should().Be(before, "the user kept the changes");

        _confirm.Answer = true;
        navigation.NavigateTo(href);

        page.WaitForAssertion(() => navigation.Uri.Should().EndWith("/sd/sales-invoice/DN0000101"));
        _confirm.Questions.Should().HaveCount(2);
    }

    [Fact, Trait("Id", "SD-UC-029-T01")]
    public void Find_SendsNumberCustomerAndPeriod()
    {
        var page = RenderAs("admin");
        Button(page, "search").Click();
        page.WaitForAssertion(() => page.LookupRows("ar-receipt-find").Should().ContainSingle());

        page.Find("[data-testid=ar-receipt-find-keyword]").Change("cr2611");
        page.Find("[data-testid=ar-receipt-find-customer]").Change("acme");
        page.Find("[data-testid=ar-receipt-find-from]").Change("2026-11-01");
        page.Find("[data-testid=ar-receipt-find-to]").Change("2026-11-30");
        page.Find("form.quro-search").Submit();

        page.WaitForAssertion(() => _api.Searches[^1].Should().Contain("clsArNo=CR2611").And.Contain("customerId=801")
            .And.Contain("fromDt=2026-11-01").And.Contain("toDt=2026-11-30"));
        page.LookupRows("ar-receipt-find").Should().ContainSingle();
    }

    [Fact, Trait("Id", "SD-UC-031-T01"), Trait("Rule", "SD-BR-260"), Trait("Rule", "SD-BR-118")]
    public async Task ApplyCredit_SavesPathCInTheWindow_AndClosingReadsTheReceiptAgain()
    {
        var page = Open();
        Lines(page).Select(0);

        Button(page, "apply-credit").Click();
        page.WaitForAssertion(() => ApplyLines(page).Rows.Should().HaveCount(1));
        page.Find("[data-testid=credit-memo-apply-receipt-doc-no]").TextContent.Should().Be("DN0000101");
        _api.Paths.Should().Contain("/api/sd/sales-invoices/801/credit-applications?applyFlag=C");
        page.WaitForAssertion(() => _api.Paths.Should().Contain("/api/sd/credit-applications?salesInvoiceIds=801"));
        (await ApplyLines(page).EditAsync(0, "clsAmt", "10")).Should().BeTrue();
        page.Find("[data-testid=credit-memo-apply-receipt-toolbar-save]").Click();

        page.WaitForAssertion(() => _api.Applied.Should().ContainSingle());
        _api.Applied[0].Lines.Select(l => (l.Id, l.CreditMemoId, l.ClsAmt)).Should().Equal(((long?)null, 951L, 10m));
        page.WaitForAssertion(() => History(page).Rows.Should().HaveCount(1));

        page.Find("[data-testid=ar-receipt-apply-window-close]").Click();

        page.WaitForAssertion(() => page.FindAll("[data-testid=ar-receipt-apply-window]").Should().BeEmpty());
        page.WaitForAssertion(() => Lines(page).Column("creditAmt").Should().Equal("10.00"));
        _confirm.Questions.Should().BeEmpty("nothing was left unsaved");
    }

    [Fact, Trait("Id", "SD-UC-031-T01")]
    public async Task ClosingTheWindowWithAnAmountNotSaved_AsksFirst()
    {
        var page = Open();
        Lines(page).Select(0);
        Button(page, "apply-credit").Click();
        page.WaitForAssertion(() => ApplyLines(page).Rows.Should().HaveCount(1));
        (await ApplyLines(page).EditAsync(0, "clsAmt", "10")).Should().BeTrue();
        _confirm.Answer = false;

        page.Find("[data-testid=ar-receipt-apply-window-close]").Click();

        _confirm.Questions.Should().ContainSingle();
        page.FindAll("[data-testid=ar-receipt-apply-window]").Should().ContainSingle("no keeps the window open");
        _api.Applied.Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-031-T01")]
    public void ApplyCredit_WithReceiptChangesNotSaved_AsksToSaveFirst()
    {
        var page = Open();
        Lines(page).Select(0);
        page.Field("ar-receipt-header-remarks").Change("Late");

        Button(page, "apply-credit").Click();

        page.Find("[data-testid=ar-receipt-message]").TextContent.Should().Be("변경 내용을 먼저 저장하세요.");
        page.FindAll("[data-testid=ar-receipt-apply-window]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-031-T01")]
    public void ApplyCredit_WithoutAnInvoiceLine_AsksForOne()
    {
        _api.NoLines = true;
        var page = RenderAs("admin", "CR2611000001");
        page.WaitForAssertion(() => page.Find("[data-testid=ar-receipt-doc-no]").TextContent.Should().Be("CR2611000001"));

        Button(page, "apply-credit").Click();

        page.Find("[data-testid=ar-receipt-message]").TextContent.Should().Be("먼저 송장 줄을 고르세요.");
        page.FindAll("[data-testid=ar-receipt-apply-window]").Should().BeEmpty();
    }

    [Fact, Trait("Id", "SD-UC-031-T01")]
    public void TheWindow_LeavesTheTabTitleAndDotToTheReceiptScreen()
    {
        var tab = new ShellTabState("/sd/ar-receipt");
        var page = RenderAs("admin", "CR2611000001", tab);
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        var title = tab.Title;
        Lines(page).Select(0);

        Button(page, "apply-credit").Click();
        page.WaitForAssertion(() => ApplyLines(page).Rows.Should().HaveCount(1));

        tab.Title.Should().Be(title).And.NotBeNullOrEmpty();
        tab.IsDirty.Should().BeFalse();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_OpensTheWindowToLookOnly()
    {
        var page = RenderAs("user", "CR2611000001");
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        Lines(page).Select(0);

        Button(page, "apply-credit").Click();

        page.WaitForAssertion(() => ApplyLines(page).Rows.Should().HaveCount(1));
        page.Find("[data-testid=credit-memo-apply-receipt-toolbar-save]").HasAttribute("disabled").Should().BeTrue();
        page.Field("credit-memo-apply-receipt-header-cls-dt").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "BC-UT-214"), Trait("Rule", "BC-BR-214")]
    public void UserWithoutFullAccess_CanOnlyFind()
    {
        var page = RenderAs("user");

        Enabled(page).Should().NotContain(["save", "delete", "import-invoices", "apply-credit", "mark-delete"]);
        page.Find("[data-testid=ar-receipt-header-customer-lookup]").HasAttribute("disabled").Should().BeTrue();
        page.Field("ar-receipt-header-remarks").IsReadOnly.Should().BeTrue();
    }

    [Fact, Trait("Id", "SD-UC-029-T01")]
    public void Labels_AreTheEnglishResources_InEnglish()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("en");

        var page = Open();

        page.Find("[data-testid=ar-receipt-title] h1").TextContent.Should().Be("Receive Payment");
        Button(page, "import-invoices").TextContent.Should().Be("Import Invoices");
        Button(page, "open-invoice").TextContent.Should().Be("Open Invoice");
        Button(page, "apply-credit").TextContent.Should().Be("Apply Credit");
        Button(page, "delete").TextContent.Should().Contain("Delete Receipt");
        Lines(page).Headers.Select(h => h.Title).Should().Equal(
            "No", "Invoice Date", "Invoice No.", "Due Date", "Invoice Total", "Balance", "Payment", "Credit", "Discount");
        Totals(page, "unapplied").TextContent.Should().Contain("Unapplied Amount").And.Contain("42.00");
        Totals(page, "discount").TextContent.Should().Contain("Discount Total");
    }

    private IRenderedComponent<ArReceipt> RenderAs(string role, string? clsArNo = null, ShellTabState? tab = null)
    {
        var store = Services.GetRequiredService<AccessTokenStore>();
        var sessionId = store.Add(new LoginResponse($"token-{role}", DateTimeOffset.UtcNow.AddHours(24), "kim", "Kim", role, false, "ko"));
        _auth.SetAuthorized("kim");
        _auth.SetRoles(role);
        _auth.SetClaims(new Claim(WebAuthClaims.SessionId, sessionId));
        var page = Render<ArReceipt>(p =>
        {
            p.Add(x => x.ClsArNo, clsArNo);
            if (tab is not null)
            {
                p.AddCascadingValue(tab);
            }
        });
        page.WaitForElement("[data-testid=ar-receipt-header-customer-name]");
        return page;
    }

    private IRenderedComponent<ArReceipt> Open()
    {
        var page = RenderAs("admin", "CR2611000001");
        page.WaitForAssertion(() => page.Find("[data-testid=ar-receipt-doc-no]").TextContent.Should().Be("CR2611000001"));
        page.WaitForAssertion(() => Lines(page).Rows.Should().HaveCount(1));
        return page;
    }

    private static void PickCustomer(IRenderedComponent<ArReceipt> page)
    {
        page.Find("[data-testid=ar-receipt-header-customer-lookup]").Click();
        page.WaitForAssertion(() => page.LookupRows("ar-receipt-customer-lookup").Should().NotBeEmpty());
        page.PickLookupRow<CustomerDto, ArReceipt>("ar-receipt-customer-lookup", 0);
    }

    private static void ImportInvoice(IRenderedComponent<ArReceipt> page, int row, int offered)
    {
        Button(page, "import-invoices").Click();
        page.WaitForAssertion(() => page.LookupRows("ar-receipt-invoice-lookup").Should().HaveCount(offered));
        page.PickLookupRow<OpenSalesInvoiceDto, ArReceipt>("ar-receipt-invoice-lookup", row);
    }

    private static AngleSharp.Dom.IElement Totals(IRenderedComponent<ArReceipt> page, string part) =>
        page.Find($"[data-testid=ar-receipt-totals-{part}]");

    private static DataGridPage<ArReceiptLine> Lines(IRenderedComponent<ArReceipt> page) =>
        page.DataGrid<ArReceiptLine, ArReceipt>("ar-receipt-line");

    private static DataGridPage<CreditApplicationLine> ApplyLines(IRenderedComponent<ArReceipt> page) =>
        page.DataGrid<CreditApplicationLine, ArReceipt>("credit-memo-apply-receipt-line");

    private static DataGridPage<CreditApplicationHistoryDto> History(IRenderedComponent<ArReceipt> page) =>
        page.DataGrid<CreditApplicationHistoryDto, ArReceipt>("credit-memo-apply-receipt-history");

    private static QuroHeaderDetail<ArReceiptHeader, ArReceiptLine> Frame(IRenderedComponent<ArReceipt> page) =>
        page.FindComponent<QuroHeaderDetail<ArReceiptHeader, ArReceiptLine>>().Instance;

    private static readonly string[] LineCommands = ["add-row", "mark-delete", "restore-row", "import-invoices", "open-invoice"];

    // Row commands sit on the line panel (entry-frame.md 2), the rest on the command bar
    private static AngleSharp.Dom.IElement Button(IRenderedComponent<ArReceipt> page, string action) =>
        page.Find($"[data-testid={Screen}-{(LineCommands.Contains(action) ? "line" : "toolbar")}-{action}]");

    private static IReadOnlyList<string> Enabled(IRenderedComponent<ArReceipt> page) =>
        [.. page.FindAll("[role=toolbar] button:not([disabled])")
            .Select(b => b.GetAttribute("data-testid")!.Replace($"{Screen}-toolbar-", "").Replace($"{Screen}-line-", ""))];

    private static void Configure(HttpClient http) => http.BaseAddress = new Uri("http://api.test");

    // One line receiving 58.00 and a discount of 2.00 of invoice DN0000101 in full; the received amount is 100
    private static ArReceiptDto Receipt() => new(
        901, "CR2611000001", 801, "ACME", new DateOnly(2026, 11, 20), "CHECK", "USD", 1390m, "CHK-1", 100m, 58m, 2m, 42m, "Nov",
        [new ArReceiptLineDto(9901, 1, 801, "DN0000101", new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 5), 60m, 0m, 58m, 0m, 2m, 0m)],
        AuditTimes.Updated, AuditTimes.Created, "setup", "kim");

    /// <summary>
    /// AR receipt, customer, rate, localization and code API, and the Credit Memo applications of the receipt's invoice 801
    /// (path C, one Credit Memo of 30): a save sets what is applied, which the receipt line's Credit column shows.
    /// </summary>
    private sealed class FakeArReceiptApi : HttpMessageHandler
    {
        private static readonly CustomerDto Acme = new(
            Id: 801, CName: "ACME", ShipName: "ACME DOCK", Contact: "Kim", Contact2: null, Phone1: "555-0100", Phone2: null, Phone3: null,
            FaxNo: null, Email: null, Rep: "KIM", PriceLevel: "ACME", FreightCharge: "N", BalAmt: 70.5m, Remarks: null, Memo2: null,
            Memo3: null, Terms: "NET_30", ValidFlag: "Y", Addr1: "1 Main St", Addr2: null, City: "Springfield", State: "CA",
            Country: "USA", ZipCode: "90001", ShipAddr1: "1 Main St", ShipAddr2: null, ShipCity: "Springfield", ShipState: "CA",
            ShipCountry: "USA", ShipZipCode: "90001", ShipPhone: null, ShipFax: null, CreditLimit: 1000m, DcStatus: "A",
            StartDt: new DateOnly(2026, 1, 5), BillingFlow: "SHIP_THEN_BILL", CurrencyCode: "USD", TaxCodeId: 1,
            TaxCode: "ST10", TaxPartyType: null, BusinessRegNo: null, CeoName: null, BusinessType: null, BusinessItem: null,
            CreatedAt: AuditTimes.Created, CreatedBy: "setup", UpdatedAt: AuditTimes.Updated, UpdatedBy: "kim");

        // The first invoice has a Credit Memo of 300 applied (SD-BR-260)
        private static readonly OpenSalesInvoiceDto[] OpenInvoices =
        [
            new(811, "DN0000111", new DateOnly(2026, 11, 6), new DateOnly(2026, 12, 6), "USD", 1390m, 1000m, 700m, 300m),
            new(812, "DN0000112", new DateOnly(2026, 11, 8), new DateOnly(2026, 12, 8), "USD", 1390m, 500m, 500m, 0m),
        ];

        public List<string> OpenInvoiceQueries { get; } = [];

        public List<string> Searches { get; } = [];

        public List<SaveArReceiptRequest> Saved { get; } = [];

        public List<string> Deleted { get; } = [];

        public List<string> Paths { get; } = [];

        public List<SaveCreditApplicationRequest> Applied { get; } = [];

        /// <summary>The receipt opens without lines.</summary>
        public bool NoLines { get; set; }

        private decimal AppliedAmt => Applied.LastOrDefault()?.Lines.Sum(l => l.ClsAmt) ?? 0m;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(request.RequestUri.PathAndQuery);
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            var receipt = Receipt();
            receipt = NoLines ? receipt with { Lines = [] } : receipt with { Lines = [receipt.Lines[0] with { CreditAmt = AppliedAmt }] };
            switch (path)
            {
                case "/" + LocalizationRoutes.Base:
                    return Json(new LocalizationDto("KR", "KRW", "ko", "Asia/Seoul", "VAT", "yyyy-MM-dd", "LINE", [],
                        [new CurrencyDto("KRW", "Won", 0, "KR"), new CurrencyDto("USD", "US Dollar", 2, "US")],
                        [new CountryDecimalDto("KR", "SD", 0), new CountryDecimalDto("US", "SD", 4)],
                        [new DecimalSettingDto("SD", 2, "HALF_UP")]));
                case "/" + CodeRoutes.Base + "/AR_PAYMENT_METHOD":
                    return Json(new List<CodeItemDto> { new("CHECK", "Check"), new("CASH", "Cash") });
                case "/api/sd/customers":
                    return Json(new CustomerListDto([Acme], 1));
                case "/api/sd/customers/801":
                    return Json(Acme);
                case "/" + ExchangeRateRoutes.Base:
                    var day = DateOnly.Parse(query["from"]!, CultureInfo.InvariantCulture);
                    return Json(new List<ExchangeRateDto> { new(1, day, query["currencyCode"]!, 1382.5m, AuditTimes.Updated) });
                case "/api/sd/ar-receipts/open-invoices":
                    OpenInvoiceQueries.Add(request.RequestUri.Query);
                    return Json(OpenInvoices.Where(i => query["currencyCode"] is not { } c || i.CurrencyCode == c).ToList());
                case "/" + ArReceiptRoutes.Base when request.Method == HttpMethod.Get:
                    Searches.Add(request.RequestUri.Query);
                    return Json(new List<ArReceiptSummaryDto>
                    {
                        new(receipt.Id, receipt.ClsArNo, receipt.ClsDt, receipt.CustomerId, receipt.CustomerName, receipt.PayMethod,
                            receipt.CurrencyCode, receipt.ReceiveAmt, receipt.TotalAmt),
                    });
                case "/" + ArReceiptRoutes.Base when request.Method == HttpMethod.Post:
                case "/api/sd/ar-receipts/901" when request.Method == HttpMethod.Put:
                    Saved.Add((await request.Content!.ReadFromJsonAsync<SaveArReceiptRequest>(cancellationToken))!);
                    var saved = Saved[^1];
                    var lines = saved.Lines.Select((l, i) =>
                    {
                        var open = OpenInvoices.First(o => o.SalesInvoiceId == l.SalesInvoiceId);
                        return new ArReceiptLineDto(l.Id ?? 9800 + i, i + 1, l.SalesInvoiceId, open.DnNo, open.DnDt, open.DueDt, open.TotDnAmt,
                            open.BalAmt - l.ClsAmt - l.DcAmt, l.ClsAmt, open.CreditAmt, l.DcAmt, 0m);
                    }).ToList();
                    return Json(receipt with
                    {
                        PayMethod = saved.PayMethod!,
                        RefNo = saved.RefNo,
                        ReceiveAmt = saved.ReceiveAmt,
                        TotalAmt = lines.Sum(l => l.ClsAmt),
                        DcAmt = lines.Sum(l => l.DcAmt),
                        UnappliedAmt = saved.ReceiveAmt - lines.Sum(l => l.ClsAmt),
                        Lines = lines,
                    });
                case "/api/sd/ar-receipts/901" when request.Method == HttpMethod.Delete:
                    Deleted.Add(request.RequestUri.PathAndQuery);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                case "/api/sd/ar-receipts/901":
                    return Json(receipt);
                case "/api/sd/sales-invoices/801/credit-applications" when request.Method == HttpMethod.Put:
                    Applied.Add((await request.Content!.ReadFromJsonAsync<SaveCreditApplicationRequest>(cancellationToken))!);
                    return Json(Application());
                case "/api/sd/sales-invoices/801/credit-applications":
                    return Json(Application());
                case "/api/sd/credit-applications":
                    return Json(AppliedAmt == 0m
                        ? []
                        : new List<CreditApplicationHistoryDto>
                        {
                            new(9601, 801, "DN0000101", "C", new DateOnly(2026, 12, 5), 951, "CM0000009", new DateOnly(2026, 11, 20), 30m,
                                AppliedAmt, 30m - AppliedAmt),
                        });
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        // Invoice 801 in path C: CM0000009 with 30, as a saved line once something is applied
        private CreditApplicationDto Application() => new(
            801, "DN0000101", "OP", 801, "ACME", "USD", "C", 60m, 0m, AppliedAmt, AppliedAmt, 60m - AppliedAmt,
            AppliedAmt == 0m ? null : new DateOnly(2026, 12, 5),
            AppliedAmt < 30m ? [new AvailableCreditMemoDto(951, "CM0000009", new DateOnly(2026, 11, 20), 30m, 30m - AppliedAmt)] : [],
            AppliedAmt == 0m
                ? []
                : [new CreditApplicationLineDto(9601, 951, "CM0000009", new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 5), 30m, 30m, AppliedAmt,
                    30m - AppliedAmt, 0m)],
            AuditTimes.Updated, 30m - AppliedAmt);

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
