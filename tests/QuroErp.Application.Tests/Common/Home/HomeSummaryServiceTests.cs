using System.Data;
using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Roles;
using QuroErp.Application.Common;
using QuroErp.Application.Common.Home;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Contracts.Common.Home;
using QuroErp.Domain.Common.Auth;
using QuroErp.Domain.Common.Home;

namespace QuroErp.Application.Tests.Common.Home;

/// <summary>
/// The home summary (TASK-CORE-039, app-shell.md 7.1, 7.2): a value per screen the role has, null and not read without it, the
/// period in the company time zone and the base currency decimals. The SQL is covered by HomeSummaryRepositoryTests.
/// </summary>
public class HomeSummaryServiceTests
{
    private const string Role = "clerk";

    private static readonly string[] AllScreens =
    [
        ScreenPaths.SalesOrder, ScreenPaths.ItemListReport, ScreenPaths.SupplierInvoice, ScreenPaths.PurchaseOrder,
        ScreenPaths.GoodsReceipt, ScreenPaths.ApPayment, ScreenPaths.Shipment, ScreenPaths.SalesInvoice, ScreenPaths.ArReceipt,
    ];

    private readonly FakeHomeSummaryRepository _repository = new();
    private readonly List<RoleMenuGrant> _grants = [];
    private CompanyLocalizationRow? _company = new("KR", "KRW", "ko", "DOCUMENT", "Asia/Seoul");
    private IBusinessClock _clock = new FakeTodayClock(new DateOnly(2026, 12, 12));

    private HomeSummaryService Service()
    {
        var roles = StubProxy.Create<IRoleRepository>((method, _) => method.Name == nameof(IRoleRepository.FindPermissionsAsync)
            ? Task.FromResult<IReadOnlyList<RoleMenuGrant>>(_grants.ToList())
            : throw new NotSupportedException(method.Name));
        var localization = StubProxy.Create<ILocalizationRepository>((method, _) => method.Name switch
        {
            nameof(ILocalizationRepository.FindCompanyAsync) => Task.FromResult(_company),
            nameof(ILocalizationRepository.FindCurrenciesAsync) => Task.FromResult<IReadOnlyList<CurrencyRow>>(
                [new(1, "KRW", 0, true, "KR"), new(2, "USD", 2, true, "US")]),
            _ => throw new NotSupportedException(method.Name),
        });
        var unitOfWork = new FakeUnitOfWorkFactory();
        return new HomeSummaryService(
            _repository, localization, new MenuPermissionService(roles, unitOfWork), unitOfWork, new FixedCompanyContext(), _clock);
    }

    private void Grant(params string[] paths) => _grants.AddRange(paths.Select(p => new RoleMenuGrant(p, false)));

    [Fact, Trait("Id", "CORE-039-UT-05")]
    public async Task EveryScreen_GivesEveryValue_ReadOnlyMenusAreEnough()
    {
        Grant(AllScreens);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        summary.BaseCurrencyCode.Should().Be("KRW");
        summary.SalesOrderBaseAmt.Should().Be(1_235m);
        summary.OpenSalesOrders.Should().Be(new HomeOpenSalesOrdersDto(3, 2));
        summary.NegativeStock.Should().Be(4);
        summary.ApOpenInvoices.Should().Be(new HomeApOpenInvoicesDto(2, 47_512m));
        // Shipment step: SO and RE orders; payment step: the OP and PA invoices
        summary.Steps.Should().Be(new HomeStepCountsDto(6, 7, 8, 2, 5, 9, 150));
        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(2, 1, 3, 4));
    }

    [Fact, Trait("Id", "BC-UT-611")]
    public async Task PendingConfirm_CountsTheDrafts_OfEachDocumentWhoseScreenTheRoleHas()
    {
        // Two draft sales orders; the role has the sales order and goods receipt screens only
        Grant(ScreenPaths.SalesOrder, ScreenPaths.GoodsReceipt);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(2, null, 3, null));
        _repository.Calls.Should().ContainSingle(c => c == nameof(IHomeSummaryRepository.CountDraftDocumentsAsync));
    }

    [Fact, Trait("Id", "BC-UT-611")]
    public async Task PendingConfirm_IsNullForEveryDocument_WhenTheRoleHasNoneOfTheirScreens()
    {
        Grant(ScreenPaths.ItemListReport, ScreenPaths.PurchaseOrder);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(null, null, null, null));
        _repository.Calls.Should().NotContain(nameof(IHomeSummaryRepository.CountDraftDocumentsAsync));
    }

    [Fact, Trait("Id", "CORE-039-UT-06")]
    public async Task WithoutARole_OrWithoutAnyScreen_EveryValueIsNull_AndNothingIsRead()
    {
        foreach (var role in new string?[] { null, Role })
        {
            var summary = await Service().GetAsync(role, CancellationToken.None);

            summary.SalesOrderBaseAmt.Should().BeNull();
            summary.OpenSalesOrders.Should().BeNull();
            summary.NegativeStock.Should().BeNull();
            summary.ApOpenInvoices.Should().BeNull();
            summary.Steps.Should().Be(new HomeStepCountsDto(null, null, null, null, null, null, null));
            summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(null, null, null, null));
            summary.PeriodFrom.Should().Be(new DateOnly(2026, 12, 1));
        }
        _repository.Calls.Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-039-UT-07")]
    public async Task EachValue_FollowsTheMenuOfItsOwnScreen()
    {
        // Shipment and payment only: their step counts come from the order and invoice reads, the cards stay hidden
        Grant(ScreenPaths.Shipment, ScreenPaths.ApPayment);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        summary.SalesOrderBaseAmt.Should().BeNull();
        summary.OpenSalesOrders.Should().BeNull();
        summary.NegativeStock.Should().BeNull();
        summary.ApOpenInvoices.Should().BeNull();
        summary.Steps.Should().Be(new HomeStepCountsDto(null, null, null, 2, 5, null, null));
        summary.PendingConfirm.Should().Be(new HomePendingConfirmDto(null, 1, null, null));
        _repository.Calls.Should().BeEquivalentTo(
            nameof(IHomeSummaryRepository.CountOpenSalesOrdersAsync), nameof(IHomeSummaryRepository.FindOpenSupplierInvoicesAsync),
            nameof(IHomeSummaryRepository.CountDraftDocumentsAsync));
    }

    [Theory, Trait("Id", "CORE-039-UT-08")]
    [InlineData("/sd/sales-order", true, true, false, false)]
    [InlineData("/mm/report-item-list", false, false, true, false)]
    [InlineData("/mm/supplier-invoice", false, false, false, true)]
    public async Task ACard_ShowsOnlyWithItsScreen(string path, bool amount, bool open, bool negative, bool ap)
    {
        Grant(path);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        (summary.SalesOrderBaseAmt is not null).Should().Be(amount);
        (summary.OpenSalesOrders is not null).Should().Be(open);
        (summary.NegativeStock is not null).Should().Be(negative);
        (summary.ApOpenInvoices is not null).Should().Be(ap);
    }

    [Theory, Trait("Id", "CORE-039-UT-09")]
    [InlineData("America/New_York", 2026, 11, 1, 2026, 11, 30)]
    [InlineData("Asia/Seoul", 2026, 12, 1, 2026, 12, 1)]
    public async Task ThePeriod_IsThisMonthToToday_InTheCompanyTimeZone(
        string timeZone, int fromYear, int fromMonth, int fromDay, int toYear, int toMonth, int toDay)
    {
        // 03:00 UTC on 1 December is still 30 November in New York and already 1 December in Seoul
        _clock = new BusinessClock(new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero)), () => timeZone);
        Grant(ScreenPaths.SalesOrder);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        var from = new DateOnly(fromYear, fromMonth, fromDay);
        var to = new DateOnly(toYear, toMonth, toDay);
        (summary.PeriodFrom, summary.PeriodTo).Should().Be((from, to));
        _repository.Period.Should().Be((from, to));
    }

    [Fact, Trait("Id", "CORE-039-UT-10")]
    public async Task AUsdCompany_RoundsTheAmountsToTwoDecimals()
    {
        _company = new("US", "USD", "en", "DOCUMENT", "America/New_York");
        _repository.SalesOrderBaseAmt = 99.995m;
        _repository.OpenInvoices = [new(10_000m, 7.41m, 3_333m), new(50m, 50m, 12.34m)];
        Grant(ScreenPaths.SalesOrder, ScreenPaths.SupplierInvoice);

        var summary = await Service().GetAsync(Role, CancellationToken.None);

        summary.BaseCurrencyCode.Should().Be("USD");
        summary.SalesOrderBaseAmt.Should().Be(100.00m);
        summary.ApOpenInvoices.Should().Be(new HomeApOpenInvoicesDto(2, 14.81m));
    }

    private sealed class FakeTodayClock(DateOnly today) : IBusinessClock
    {
        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public DateOnly Today() => today;

        public DateTimeOffset ToCompanyTime(DateTimeOffset at) => at;

        public void Reset()
        {
        }
    }

    private sealed class FakeHomeSummaryRepository : IHomeSummaryRepository
    {
        public List<string> Calls { get; } = [];

        public (DateOnly From, DateOnly To)? Period { get; private set; }

        public decimal SalesOrderBaseAmt { get; set; } = 1_234.5m;

        public IReadOnlyList<HomeOpenInvoice> OpenInvoices { get; set; } = [new(100m, 135_050m, 33.33m), new(10_000m, 10_000m, 2_500m)];

        public Task<decimal> SumSalesOrderBaseAmtAsync(
            DateOnly fromDt, DateOnly toDt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Period = (fromDt, toDt);
            return Read(SalesOrderBaseAmt);
        }

        public Task<HomeOpenSalesOrderCounts> CountOpenSalesOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Read(new HomeOpenSalesOrderCounts(3, 2));

        public Task<int> CountNegativeStockAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Read(4);

        public Task<IReadOnlyList<HomeOpenInvoice>> FindOpenSupplierInvoicesAsync(
            long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Read(OpenInvoices);

        public Task<int> CountDraftPurchaseOrdersAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Read(6);

        public Task<int> CountPurchaseOrdersToReceiveAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Read(7);

        public Task<int> CountReceiptsToInvoiceAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Read(8);

        public Task<int> CountShipmentsToBillAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) => Read(9);

        public Task<int> CountSalesInvoicesToCollectAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Read(150);

        public Task<HomeDraftDocumentCounts> CountDraftDocumentsAsync(long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Read(new HomeDraftDocumentCounts(2, 1, 3, 4));

        private Task<T> Read<T>(T value, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        {
            Calls.Add(caller);
            return Task.FromResult(value);
        }
    }
}

/// <summary>An interface whose calls go to one handler, for fakes that need only a few members.</summary>
public class StubProxy : DispatchProxy
{
    private Func<MethodInfo, object?[]?, object?> _handler = (m, _) => throw new NotSupportedException(m.Name);

    public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
        where T : class
    {
        var proxy = Create<T, StubProxy>();
        ((StubProxy)(object)proxy)._handler = handler;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => _handler(targetMethod!, args);
}
