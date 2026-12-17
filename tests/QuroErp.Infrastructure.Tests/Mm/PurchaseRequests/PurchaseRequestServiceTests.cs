using System.Data;
using System.Text.RegularExpressions;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.BusinessPlaces;
using QuroErp.Application.Bc.FieldPolicies;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.Tax;
using QuroErp.Application.Common;
using QuroErp.Application.Common.DocumentNumbers;
using QuroErp.Application.Common.Persistence;
using QuroErp.Application.Mm.PurchaseOrders;
using QuroErp.Application.Mm.PurchaseRequests;
using QuroErp.Application.Mm.Warehouses;
using QuroErp.Contracts.Mm.PurchaseOrders;
using QuroErp.Contracts.Mm.PurchaseRequests;
using QuroErp.Domain.Bc.FieldPolicies;
using QuroErp.Domain.Common;
using QuroErp.Domain.Mm.PurchaseRequests;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;
using QuroErp.Infrastructure.Tests.Mm.PurchaseOrders;

namespace QuroErp.Infrastructure.Tests.Mm.PurchaseRequests;

/// <summary>
/// PurchaseRequestService and the purchase order request import with the Dapper repositories on real PostgreSQL (MM-UC-031). It
/// shares the purchase order schema; each test makes its own vendors and items, so lists are filtered by them.
/// </summary>
[Collection(PurchaseOrderSchemaDefinition.Name)]
public partial class PurchaseRequestServiceTests(AuthSchemaFixture db)
{
    private static readonly DateOnly RequestDt = new(2026, 12, 14);
    private static readonly CancellationToken None = CancellationToken.None;

    private PurchaseRequestService Requests => new(
        db.Get<IPurchaseRequestRepository>(), new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        db.Get<IWarehouseRepository>(),
        new FieldPolicyService(
            db.Get<IFieldPolicyRepository>(), db.Get<ICountryPackProvider>(), db.Get<ILocalizationRepository>(), db.Get<IUnitOfWorkFactory>(),
            db.Company),
        db.Get<IUnitOfWorkFactory>(), db.Company);

    private PurchaseOrderService Orders => OrdersWith(db.Get<IPurchaseRequestRepository>());

    private PurchaseOrderService OrdersWith(IPurchaseRequestRepository requests) => new(
        db.Get<IPurchaseOrderRepository>(), db.Get<ITaxRepository>(), new TaxAreaRateProvider(db.Get<ITaxRepository>(), db.Company),
        db.Get<ILocalizationRepository>(), db.Get<IBusinessPlaceRepository>(), new DocumentNumberService(db.Get<IDocumentNumberRepository>(), db.Company),
        db.Get<IWarehouseRepository>(), db.Get<IUnitOfWorkFactory>(), db.Company,
        new PurchaseRequestLinks(requests, db.Company));

    [DatabaseFact, Trait("Id", "MM-UT-551"), Trait("Id", "MM-UT-552"), Trait("Rule", "MM-BR-551"), Trait("Rule", "MM-BR-552")]
    public async Task Create_NumbersAnOpenRequest_ForTheSignedInUser_AndChecksTheEntry()
    {
        var m = await MastersAsync();

        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m), Line(m, m.Service, 1m, m.Vendor)), m.User, "kim", None);
        var needBefore = () => Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)) with { NeedDt = RequestDt.AddDays(-1) }, m.User, "kim", None);
        var zeroQty = () => Requests.CreateAsync(Request(m, Line(m, m.Item, 5m), Line(m, m.Item, 0m)), m.User, "kim", None);
        var noRequester = () => Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), null, "api", None);

        PrNumber().IsMatch(pr.RequestNo).Should().BeTrue(pr.RequestNo);
        (pr.Status, pr.RequesterId, pr.RequesterName, pr.NeedDt).Should().Be((PurchaseRequestStatus.Open, m.User, m.UserId, RequestDt.AddDays(3)));
        pr.Lines.Select(l => (l.Seq, l.ItemId, l.Qty, l.WarehouseId, l.VendorId, l.OrderedQty, l.RemainingQty))
            .Should().Equal((1, m.Item, 5m, m.Warehouse, (long?)null, 0m, 5m), (2, m.Service, 1m, m.Warehouse, m.Vendor, 0m, 1m));
        (await needBefore.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(0);
        (await zeroQty.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(2);
        (await noRequester.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PurchaseRequestService.RequiredCode);
        (await Requests.SearchAsync(new(pr.RequestNo, m.User, RequestDt, RequestDt, PurchaseRequestStatus.Open), None))
            .Should().ContainSingle(s => s.Id == pr.Id && s.LineCount == 2);
    }

    [DatabaseFact, Trait("Id", "MM-UT-551"), Trait("Rule", "MM-BR-551")]
    public async Task Update_ByAnotherUser_KeepsTheStoredRequester()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), m.User, "kim", None);

        var changed = await Requests.UpdateAsync(
            pr.Id, Request(m, pr.UpdatedAt, Line(m, m.Item, 6m, id: pr.Lines[0].Id)), other.User, other.UserId, None);

        (changed.RequesterId, changed.RequesterName, changed.UpdatedBy, changed.Lines[0].Qty)
            .Should().Be((m.User, m.UserId, other.UserId, 6m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-031-T01"), Trait("Id", "MM-UT-553"), Trait("Id", "MM-UT-554"), Trait("Id", "MM-UT-555")]
    public async Task TwoRequestLines_GoToOneOrder_AndTheRequestsFollowTheOrderedQuantity()
    {
        var m = await MastersAsync();
        var first = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), m.User, "kim", None);
        var second = await Requests.CreateAsync(Request(m, Line(m, m.Item, 4m, m.Vendor)), m.User, "kim", None);

        var open = await OpenLinesAsync(m);
        open.Select(l => (l.RequestNo, l.RemainingQty)).Should().Equal((first.RequestNo, 5m), (second.RequestNo, 4m));

        // The whole first line and half of the second, on one order
        var po = await Orders.CreateAsync(
            PoRequest(m, PoLine(m, 5m, open[0].PurchaseRequestLineId), PoLine(m, 2m, open[1].PurchaseRequestLineId)), "kim", None);

        po.Lines.Select(l => l.PurchaseRequestLineId).Should().Equal(open[0].PurchaseRequestLineId, open[1].PurchaseRequestLineId);
        var (a, b) = (await Requests.GetAsync(first.Id, None), await Requests.GetAsync(second.Id, None));
        (a.Status, a.Lines[0].OrderedQty, b.Status, b.Lines[0].OrderedQty, b.Lines[0].RemainingQty)
            .Should().Be((PurchaseRequestStatus.Ordered, 5m, PurchaseRequestStatus.Ordered, 2m, 2m));
        (await OpenLinesAsync(m)).Should().ContainSingle(l => l.RequestNo == second.RequestNo && l.RemainingQty == 2m);

        // MM-BR-555: a smaller line, then the order deleted, give the quantity back
        var changed = await Orders.UpdateAsync(po.Id, PoRequest(m, po.UpdatedAt,
            ToRequest(po.Lines[0]) with { PoQty = 3m }, ToRequest(po.Lines[1])), "kim", None);
        (await Requests.GetAsync(first.Id, None)).Lines[0].OrderedQty.Should().Be(3m, "the link stays when the line is saved again");
        await Orders.DeleteAsync(changed.Id, changed.UpdatedAt, None);
        var (c, d) = (await Requests.GetAsync(first.Id, None), await Requests.GetAsync(second.Id, None));
        (c.Status, c.Lines[0].OrderedQty, d.Status, d.Lines[0].OrderedQty)
            .Should().Be((PurchaseRequestStatus.Open, 0m, PurchaseRequestStatus.Open, 0m));
    }

    [DatabaseFact, Trait("Id", "MM-UC-031-T02"), Trait("Id", "MM-UT-554")]
    public async Task ALineWishingAnotherVendor_IsNotListed_AndCannotBeTaken()
    {
        var m = await MastersAsync();
        var other = await MastersAsync();
        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m, other.Vendor), Line(m, m.Item, 2m)), m.User, "kim", None);

        var open = await OpenLinesAsync(m);
        var take = () => Orders.CreateAsync(PoRequest(m, PoLine(m, 1m, pr.Lines[0].Id)), "kim", None);
        var tooMuch = () => Orders.CreateAsync(PoRequest(m, PoLine(m, 3m, pr.Lines[1].Id)), "kim", None);

        open.Should().ContainSingle().Which.PurchaseRequestLineId.Should().Be(pr.Lines[1].Id);
        (await Requests.OpenLinesAsync(other.Vendor, None)).Should().Contain(l => l.PurchaseRequestLineId == pr.Lines[0].Id);
        var error = (await take.Should().ThrowAsync<DomainException>()).Which;
        (error.Code, error.Args[0], error.Args[1]).Should().Be((PurchaseRequestRules.ImportCode, (object)pr.RequestNo, (object)1));
        (await tooMuch.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PurchaseRequestRules.ImportCode);
        (await Orders.SearchAsync(new(null, m.Vendor, null, null, null), None)).Should().BeEmpty();
    }

    [DatabaseFact, Trait("Id", "MM-UC-031-T03"), Trait("Id", "MM-UT-553"), Trait("Id", "MM-UT-554")]
    public async Task AClosedRequest_IsNotListed_AndTakingFromItIs422_UntilItIsReopened()
    {
        var m = await MastersAsync();
        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), m.User, "kim", None);

        var closed = await Requests.CloseAsync(pr.Id, pr.UpdatedAt, "lee", None);
        var take = () => Orders.CreateAsync(PoRequest(m, PoLine(m, 1m, pr.Lines[0].Id)), "kim", None);
        var closeAgain = () => Requests.CloseAsync(closed.Id, closed.UpdatedAt, "lee", None);
        var edit = () => Requests.UpdateAsync(closed.Id, Request(m, closed.UpdatedAt, Line(m, m.Item, 6m, id: closed.Lines[0].Id)), m.User, "kim", None);

        closed.Status.Should().Be(PurchaseRequestStatus.Closed);
        (await OpenLinesAsync(m)).Should().BeEmpty();
        (await take.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PurchaseRequestRules.ImportCode);
        (await closeAgain.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PurchaseRequestRules.ChangeCode);
        (await edit.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(PurchaseRequestRules.ChangeCode);

        var reopened = await Requests.ReopenAsync(closed.Id, closed.UpdatedAt, "lee", None);
        reopened.Status.Should().Be(PurchaseRequestStatus.Open);
        (await OpenLinesAsync(m)).Should().ContainSingle();
    }

    [DatabaseFact, Trait("Id", "MM-UT-553"), Trait("Rule", "MM-BR-553"), Trait("Rule", "MM-BR-023")]
    public async Task ACancelledOrder_NoLongerCounts_AndAClosedRequestStaysClosed()
    {
        var m = await MastersAsync();
        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), m.User, "kim", None);
        var draft = await Orders.CreateAsync(PoRequest(m, PoLine(m, 2m, pr.Lines[0].Id)), "kim", None);
        var approved = await Orders.ApproveAsync(draft.Id, draft.UpdatedAt, "lee", None);
        var ordered = await Requests.GetAsync(pr.Id, None);
        var closed = await Requests.CloseAsync(pr.Id, ordered.UpdatedAt, "lee", None);

        // The order keeps what it took from the closed request when it is saved again
        var saved = await Orders.UpdateAsync(approved.Id, PoRequest(m, approved.UpdatedAt, ToRequest(approved.Lines[0])), "kim", None);
        await Orders.CancelAsync(saved.Id, saved.UpdatedAt, "lee", None);
        var afterCancel = await Requests.GetAsync(pr.Id, None);
        var reopened = await Requests.ReopenAsync(pr.Id, afterCancel.UpdatedAt, "lee", None);

        (ordered.Status, ordered.Lines[0].OrderedQty).Should().Be((PurchaseRequestStatus.Ordered, 2m));
        (afterCancel.Status, afterCancel.Lines[0].OrderedQty).Should().Be((PurchaseRequestStatus.Closed, 0m));
        afterCancel.UpdatedAt.Should().Be(closed.UpdatedAt, "the recalculation does not make the request screen stale");
        reopened.Status.Should().Be(PurchaseRequestStatus.Open);
    }

    [DatabaseFact, Trait("Id", "MM-UT-555"), Trait("Rule", "MM-BR-555"), Trait("Rule", "MM-BR-553")]
    public async Task ASaveAndACancelAtTheSameTime_LeaveTheOrderedQuantityOfTheLinesNotCancelled()
    {
        var m = await MastersAsync();
        for (var round = 0; round < 5; round++)
        {
            var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 10m)), m.User, "kim", None);
            var line = pr.Lines[0].Id;
            var draftA = await Orders.CreateAsync(PoRequest(m, PoLine(m, 2m, line)), "kim", None);
            var a = await Orders.ApproveAsync(draftA.Id, draftA.UpdatedAt, "lee", None);
            var b = await Orders.CreateAsync(PoRequest(m, PoLine(m, 3m, line)), "kim", None);

            // A's cancel waits a moment after reading the links; B's save, which links R once more, starts in that moment. Each runs
            // on its own connection. Without the request lock A would write a quantity that misses B's new line.
            var gated = new LinksReadGate(db.Get<IPurchaseRequestRepository>());
            var cancel = Task.Run(() => OrdersWith(gated).CancelAsync(a.Id, a.UpdatedAt, "lee", None));
            await gated.Read.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var save = Task.Run(() => Orders.UpdateAsync(b.Id, PoRequest(m, b.UpdatedAt, ToRequest(b.Lines[0]), PoLine(m, 4m, line)), "kim", None));
            await Task.WhenAll(cancel, save);

            await using var connection = new NpgsqlConnection(db.ConnectionString);
            var notCancelled = await connection.ExecuteScalarAsync<decimal>(
                """
                SELECT coalesce(sum(l.po_qty), 0) FROM mm_purchase_order_line l JOIN mm_purchase_order p ON p.id = l.purchase_order_id
                WHERE l.purchase_request_line_id = @Line AND p.status <> 'CN'
                """,
                new { Line = line });
            var after = await Requests.GetAsync(pr.Id, None);
            (notCancelled, after.Lines[0].OrderedQty, after.Status).Should().Be((7m, 7m, PurchaseRequestStatus.Ordered), $"round {round}");
        }
    }

    [DatabaseFact, Trait("Id", "MM-UT-556"), Trait("Rule", "MM-BR-556")]
    public async Task OrderedLines_CannotBeRemovedOrReduced_AndTheRequestCannotBeDeleted()
    {
        var m = await MastersAsync();
        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m), Line(m, m.Service, 1m)), m.User, "kim", None);
        await Orders.CreateAsync(PoRequest(m, PoLine(m, 3m, pr.Lines[0].Id)), "kim", None);
        pr = await Requests.GetAsync(pr.Id, None);
        var (orderedLine, freeLine) = (pr.Lines[0], pr.Lines[1]);

        var reduce = () => Requests.UpdateAsync(pr.Id, Request(m, pr.UpdatedAt, Line(m, m.Item, 2m, id: orderedLine.Id)), m.User, "kim", None);
        var remove = () => Requests.UpdateAsync(pr.Id, Request(m, pr.UpdatedAt, Line(m, m.Service, 1m, id: freeLine.Id)), m.User, "kim", None);
        var delete = () => Requests.DeleteAsync(pr.Id, pr.UpdatedAt, None);

        foreach (var act in new Func<Task>[] { reduce, remove, delete })
        {
            (await act.Should().ThrowAsync<DomainException>()).Which.Args.Should().Equal(pr.RequestNo);
        }
        var kept = await Requests.UpdateAsync(
            pr.Id, Request(m, pr.UpdatedAt, Line(m, m.Item, 3m, id: orderedLine.Id), Line(m, m.Item, 1m)), m.User, "kim", None);
        kept.Lines.Select(l => (l.Id == orderedLine.Id, l.Seq, l.Qty, l.OrderedQty)).Should().Equal((true, 1, 3m, 3m), (false, 2, 1m, 0m));
        var stale = () => Requests.UpdateAsync(pr.Id, Request(m, pr.UpdatedAt, Line(m, m.Item, 3m, id: orderedLine.Id)), m.User, "kim", None);
        await stale.Should().ThrowAsync<ConcurrencyException>();
    }

    [DatabaseFact, Trait("Id", "MM-UT-556"), Trait("Rule", "MM-BR-556"), Trait("Rule", "MM-BR-555")]
    public async Task ARequestWithoutOrderedLines_IsDeleted_AndACancelledOrderLetsGoOfIt()
    {
        var m = await MastersAsync();
        var pr = await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), m.User, "kim", None);
        var draft = await Orders.CreateAsync(PoRequest(m, PoLine(m, 2m, pr.Lines[0].Id)), "kim", None);
        var approved = await Orders.ApproveAsync(draft.Id, draft.UpdatedAt, "lee", None);
        await Orders.CancelAsync(approved.Id, approved.UpdatedAt, "lee", None);
        pr = await Requests.GetAsync(pr.Id, None);

        await Requests.DeleteAsync(pr.Id, pr.UpdatedAt, None);

        var gone = () => Requests.GetAsync(pr.Id, None);
        await gone.Should().ThrowAsync<NotFoundException>();
        (await Orders.GetAsync(approved.Id, None)).Lines[0].PurchaseRequestLineId.Should().BeNull();
    }

    [DatabaseFact, Trait("Id", "BC-UT-432"), Trait("Rule", "BC-BR-432")]
    public async Task Save_UsesTheScreenFieldPolicy_ForHeaderAndLines()
    {
        var m = await MastersAsync();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            "INSERT INTO bc_field_policy (field_key, state, created_by, updated_by) VALUES ('Mm.PurchaseRequest.Line.VendorId', 'REQUIRED', 't', 't')");
        try
        {
            var act = () => Requests.CreateAsync(Request(m, Line(m, m.Item, 5m)), m.User, "kim", None);

            var error = (await act.Should().ThrowAsync<DomainException>()).Which;
            (error.Code, error.Args.Single()).Should().Be((FieldPolicyRules.RequiredEmptyCode, (object)"Mm.PurchaseRequest.Line.VendorId"));
            (await Requests.CreateAsync(Request(m, Line(m, m.Item, 5m, m.Vendor)), m.User, "kim", None)).Lines.Should().ContainSingle();
        }
        finally
        {
            await connection.ExecuteAsync("DELETE FROM bc_field_policy WHERE field_key = 'Mm.PurchaseRequest.Line.VendorId'");
        }
    }

    [DatabaseFact, Trait("Id", "MM-UT-554")]
    public async Task OpenRequestLines_NeedAVendor()
    {
        var act = () => Requests.OpenLinesAsync(null, None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be(PurchaseRequestService.RequiredCode);
    }

    private async Task<List<OpenPurchaseRequestLineDto>> OpenLinesAsync(Masters m) =>
        [.. (await Requests.OpenLinesAsync(m.Vendor, None)).Where(l => l.ItemId == m.Item || l.ItemId == m.Service)];

    private static SavePurchaseRequestRequest Request(Masters m, params SavePurchaseRequestLineRequest[] lines) => Request(m, null, lines);

    private static SavePurchaseRequestRequest Request(Masters m, DateTimeOffset? updatedAt, params SavePurchaseRequestLineRequest[] lines) => new()
    {
        RequestDt = RequestDt,
        NeedDt = RequestDt.AddDays(3),
        Remarks = "Spare parts",
        Lines = lines,
        UpdatedAt = updatedAt,
    };

    private static SavePurchaseRequestLineRequest Line(Masters m, long item, decimal qty, long? vendor = null, long? id = null) => new()
    {
        Id = id,
        ItemId = item,
        Qty = qty,
        WarehouseId = m.Warehouse,
        VendorId = vendor,
    };

    private static SavePurchaseOrderRequest PoRequest(Masters m, params SavePurchaseOrderLineRequest[] lines) => PoRequest(m, null, lines);

    private static SavePurchaseOrderRequest PoRequest(Masters m, DateTimeOffset? updatedAt, params SavePurchaseOrderLineRequest[] lines) =>
        new(m.Vendor, RequestDt, "USD", null, null, RequestDt.AddDays(7), m.Warehouse, null, "kim", null, lines, updatedAt, UpdateVendorPrice: false);

    private static SavePurchaseOrderLineRequest PoLine(Masters m, decimal qty, long requestLineId) =>
        new(null, m.Item, null, qty, 100m, 0m, null, null, null, requestLineId);

    // A saved line sent again without its link keeps it (MM-BR-554)
    private static SavePurchaseOrderLineRequest ToRequest(PurchaseOrderLineDto l) =>
        new(l.Id, l.ItemId, l.ItemName, l.PoQty, l.PoPrc, l.DcRate, l.DueDt, l.WarehouseId, l.TaxCodeId);

    private sealed record Masters(long Vendor, long Item, long Service, long Warehouse, long User, string UserId);

    // A vendor with a 10% VAT default tax code, an inventory and a service item, the first warehouse in use and a user
    private async Task<Masters> MastersAsync()
    {
        var key = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        var ids = await connection.QuerySingleAsync<(long Vendor, long Item, long Service, long Warehouse, long User)>(
            """
            WITH t AS (INSERT INTO bc_tax_code (tax_code, tax_kind, rate, created_by, updated_by)
                       VALUES ('R' || @Key, 'VAT_STANDARD', 10, 't', 't') RETURNING id),
                 v AS (INSERT INTO bc_vendor (v_name, currency_code, tax_code_id, created_by, updated_by)
                       SELECT 'Vendor ' || @Key, 'USD', id, 't', 't' FROM t RETURNING id),
                 i AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('RI' || @Key, 'Bolt', 'INVENTORY', 't', 't') RETURNING id),
                 s AS (INSERT INTO bc_item (item_cd, item_name, type, created_by, updated_by)
                       VALUES ('RS' || @Key, 'Freight', 'SERVICE', 't', 't') RETURNING id),
                 u AS (INSERT INTO sys_app_user (userid, password_hash, created_by, updated_by)
                       VALUES ('pr-' || lower(@Key), 'x', 't', 't') RETURNING id)
            SELECT (SELECT id FROM v), (SELECT id FROM i), (SELECT id FROM s),
                   (SELECT min(id) FROM bc_warehouse WHERE use_yn), (SELECT id FROM u)
            """,
            new { Key = key });
        return new Masters(ids.Vendor, ids.Item, ids.Service, ids.Warehouse, ids.User, "pr-" + key.ToLowerInvariant());
    }

    // The real repository; after the first read of the order links it tells Read and waits half a second before going on
    private sealed class LinksReadGate(IPurchaseRequestRepository inner) : IPurchaseRequestRepository
    {
        public TaskCompletionSource Read { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<PurchaseRequestOrderLink>> FindOrderLinksAsync(
            IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            var links = await inner.FindOrderLinksAsync(requestLineIds, companyId, transaction, cancellationToken);
            if (Read.TrySetResult())
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            }
            return links;
        }

        public Task<IReadOnlyList<PurchaseRequestRow>> SearchAsync(
            PurchaseRequestSearchQuery query, int limit, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.SearchAsync(query, limit, companyId, transaction, cancellationToken);

        public Task<PurchaseRequestRow?> FindAsync(long id, bool forUpdate, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindAsync(id, forUpdate, companyId, transaction, cancellationToken);

        public Task<IReadOnlyList<PurchaseRequestLineRow>> FindLinesAsync(long id, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindLinesAsync(id, companyId, transaction, cancellationToken);

        public Task<bool> UserExistsAsync(long appUserId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.UserExistsAsync(appUserId, companyId, transaction, cancellationToken);

        public Task<IReadOnlyDictionary<long, string>> FindItemTypesAsync(
            IReadOnlyCollection<long> itemIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindItemTypesAsync(itemIds, companyId, transaction, cancellationToken);

        public Task<IReadOnlySet<long>> FindUsableWarehousesAsync(
            IReadOnlyCollection<long> warehouseIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindUsableWarehousesAsync(warehouseIds, companyId, transaction, cancellationToken);

        public Task<IReadOnlySet<long>> FindVendorsAsync(
            IReadOnlyCollection<long> vendorIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindVendorsAsync(vendorIds, companyId, transaction, cancellationToken);

        public Task<long> InsertAsync(
            string requestNo, PurchaseRequestWrite request, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.InsertAsync(requestNo, request, user, companyId, transaction, cancellationToken);

        public Task<bool> UpdateAsync(
            long id, PurchaseRequestWrite request, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction,
            CancellationToken cancellationToken) =>
            inner.UpdateAsync(id, request, updatedAt, user, companyId, transaction, cancellationToken);

        public Task<bool> SetStatusAsync(
            long id, string status, DateTimeOffset updatedAt, string user, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.SetStatusAsync(id, status, updatedAt, user, companyId, transaction, cancellationToken);

        public Task<bool> DeleteAsync(long id, DateTimeOffset updatedAt, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.DeleteAsync(id, updatedAt, companyId, transaction, cancellationToken);

        public Task<IReadOnlyList<OpenPurchaseRequestLineRow>> FindOpenLinesAsync(
            long vendorId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindOpenLinesAsync(vendorId, companyId, transaction, cancellationToken);

        public Task<IReadOnlyList<PurchaseRequestLinkTarget>> LockLinkTargetsAsync(
            IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.LockLinkTargetsAsync(requestLineIds, companyId, transaction, cancellationToken);

        public Task LockRequestsAsync(
            IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.LockRequestsAsync(requestLineIds, companyId, transaction, cancellationToken);

        public Task SetOrderedQtyAsync(
            IReadOnlyDictionary<long, decimal> orderedQtys, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.SetOrderedQtyAsync(orderedQtys, companyId, transaction, cancellationToken);

        public Task<IReadOnlyList<PurchaseRequestStatusInput>> FindStatusInputsAsync(
            IReadOnlyCollection<long> requestLineIds, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.FindStatusInputsAsync(requestLineIds, companyId, transaction, cancellationToken);

        public Task RecalculateStatusAsync(long id, string status, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            inner.RecalculateStatusAsync(id, status, companyId, transaction, cancellationToken);
    }

    [GeneratedRegex(@"^PR2612\d{6}$")]
    private static partial Regex PrNumber();
}
