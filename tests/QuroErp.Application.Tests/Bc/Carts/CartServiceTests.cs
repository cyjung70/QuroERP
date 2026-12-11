using System.Data;
using FluentAssertions;
using QuroErp.Application.Bc.Carts;
using QuroErp.Application.Common.Codes;
using QuroErp.Application.Tests.Common;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Contracts.Bc.Carts;
using QuroErp.Domain.Bc.Carts;
using QuroErp.Domain.Common;

namespace QuroErp.Application.Tests.Bc.Carts;

/// <summary>The cart window (BC-UC-017, SD-BR-601~604) with fake storage. Users 7 and 8, cart numbers 1~5.</summary>
public class CartServiceTests
{
    private const long Me = 7;
    private const long Other = 8;
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly FakeCartRepository _repository = new();
    private readonly FakeUnitOfWorkFactory _uow = new();
    private readonly CartService _service;

    public CartServiceTests()
    {
        _service = new CartService(_repository, new FakeCodeValidator(), _uow, new FixedCompanyContext());
        _repository.Items.AddRange(
        [
            new("BOLT", new(10, "BOLT", "R", "Y")), new("BOLT", new(11, "BOLTG", "G", "Y")),
            new("NUT", new(20, "NUT", null, "Y")),
            new("OLD", new(30, "OLD", "R", "N")), new("OLD", new(31, "OLDG", "G", "Y")),
        ]);
    }

    [Fact, Trait("Id", "BC-UC-017-T01"), Trait("Rule", "SD-BR-602")]
    public async Task Add_PlatingRItem_AddsANewLine_AndReturnsTheCart()
    {
        var cart = await _service.AddAsync(Me, 1, new(" bolt ", 3), "kim", None);

        cart.Should().Be(new CartSummaryDto(1, 3, 1));
        _repository.Lines.Should().ContainSingle().Which.Should().Be(new NewCartLine(Me, 1, 1, 10, 3));
        _repository.Locks.Should().Equal((Me, 1));
        _uow.Commits.Should().Be(1);
    }

    [Fact, Trait("Id", "BC-UC-017-T02"), Trait("Rule", "SD-BR-602")]
    public async Task Add_ItemWithoutPlating_IsAdded()
    {
        await _service.AddAsync(Me, 2, new("NUT", 1.5m), "kim", None);

        _repository.Lines.Should().ContainSingle().Which.ItemId.Should().Be(20);
    }

    [Theory, Trait("Id", "BC-UC-017-T03"), Trait("Rule", "SD-BR-602")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(null)]
    public async Task Add_ZeroOrNegativeQty_Throws422SdE602_AndAddsNothing(int? qty)
    {
        var act = () => _service.AddAsync(Me, 1, new("BOLT", qty), "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CartRules.InvalidAddCode);
        _repository.Lines.Should().BeEmpty();
        _uow.Commits.Should().Be(0);
    }

    [Theory, Trait("Id", "BC-UC-017-T04"), Trait("Rule", "SD-BR-602")]
    [InlineData("OLD")]
    [InlineData("NONE")]
    [InlineData(" ")]
    public async Task Add_GroupWithoutAnItemInUseWithPlatingROrNone_Throws422SdE602(string group)
    {
        var act = () => _service.AddAsync(Me, 1, new(group, 1), "kim", None);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be(CartRules.InvalidAddCode);
        _repository.Lines.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-017-T05"), Trait("Id", "SD-UT-603"), Trait("Rule", "SD-BR-603")]
    public async Task Add_TheSameItemTwice_AddsTwoLines_WithTheNextSequence()
    {
        await _service.AddAsync(Me, 1, new("BOLT", 1), "kim", None);
        var cart = await _service.AddAsync(Me, 1, new("BOLT", 2), "kim", None);

        _repository.Lines.Select(l => (l.Seq, l.ItemId, l.Qty)).Should().Equal((1, 10L, 1m), (2, 10L, 2m));
        cart.Should().Be(new CartSummaryDto(1, 3, 2));
    }

    [Fact, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public async Task CartsAreKeptPerUserAndCartNumber()
    {
        await _service.AddAsync(Me, 1, new("BOLT", 1), "kim", None);
        await _service.AddAsync(Me, 2, new("BOLT", 5), "kim", None);
        await _service.AddAsync(Other, 1, new("NUT", 7), "lee", None);

        (await _service.GetSummaryAsync(Me, 1, None)).Should().Be(new CartSummaryDto(1, 1, 1));
        (await _service.GetSummaryAsync(Me, 2, None)).Should().Be(new CartSummaryDto(2, 5, 1));
        (await _service.GetSummaryAsync(Other, 1, None)).Should().Be(new CartSummaryDto(1, 7, 1));
        (await _service.GetSummaryAsync(Me, 3, None)).Should().Be(new CartSummaryDto(3, 0, 0));
        _repository.Lines.Where(l => l.AppUserId == Other).Select(l => l.Seq).Should().Equal(1);
    }

    [Fact, Trait("Id", "SD-UT-601"), Trait("Rule", "SD-BR-601")]
    public async Task ACartNumberThatIsNotACode_Throws422CommonE002()
    {
        var summary = () => _service.GetSummaryAsync(Me, 9, None);
        var add = () => _service.AddAsync(Me, 9, new("BOLT", 1), "kim", None);
        var clear = () => _service.ClearAsync(Me, 9, None);

        (await summary.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        (await add.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        (await clear.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("Common-E-002");
        _repository.Lines.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-017-T06"), Trait("Id", "SD-UT-604"), Trait("Rule", "SD-BR-604")]
    public async Task Clear_EmptiesOnlyMyCartOfThatNumber()
    {
        await _service.AddAsync(Me, 1, new("BOLT", 1), "kim", None);
        await _service.AddAsync(Me, 1, new("NUT", 1), "kim", None);
        await _service.AddAsync(Me, 2, new("BOLT", 2), "kim", None);
        await _service.AddAsync(Other, 1, new("BOLT", 3), "lee", None);

        await _service.ClearAsync(Me, 1, None);

        _repository.Lines.Select(l => (l.AppUserId, l.CartNo)).Should().BeEquivalentTo([(Me, 2), (Other, 1)]);
        (await _service.GetSummaryAsync(Me, 1, None)).LineCount.Should().Be(0);
    }

    private sealed class FakeCodeValidator : ICodeValidator
    {
        public Task EnsureValidAsync(string majorCode, string? value, CancellationToken cancellationToken) =>
            majorCode == CartRules.CartNoMajorCode && value is not ("1" or "2" or "3" or "4" or "5")
                ? throw new DomainException("Common-E-002", majorCode, value ?? "")
                : Task.CompletedTask;
    }

    private sealed class FakeCartRepository : ICartRepository
    {
        public List<(string GroupCd, CartCandidate Item)> Items { get; } = [];

        public List<NewCartLine> Lines { get; } = [];

        public List<(long AppUserId, int CartNo)> Locks { get; } = [];

        private IEnumerable<NewCartLine> Cart(long appUserId, int cartNo) => Lines.Where(l => l.AppUserId == appUserId && l.CartNo == cartNo);

        public Task<CartTotals> GetTotalsAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(new CartTotals(Cart(appUserId, cartNo).Sum(l => l.Qty), Cart(appUserId, cartNo).Count()));

        public Task<IReadOnlyList<CartCandidate>> FindGroupItemsAsync(
            string itemGroupCd, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CartCandidate>>(Items.Where(i => i.GroupCd == itemGroupCd).Select(i => i.Item).ToList());

        public Task LockAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Locks.Add((appUserId, cartNo));
            return Task.CompletedTask;
        }

        public Task<int?> GetMaxSeqAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(Cart(appUserId, cartNo).Select(l => (int?)l.Seq).Max());

        public Task InsertAsync(NewCartLine line, string createdBy, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Lines.Add(line);
            return Task.CompletedTask;
        }

        // The cart content reads (BC-UC-020) are tested with their own fake in the Api tests
        public Task<IReadOnlyList<CartLine>> FindLinesAsync(
            long appUserId, int? cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CartLine>>([]);

        public Task ClearAsync(long appUserId, int cartNo, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Lines.RemoveAll(l => l.AppUserId == appUserId && l.CartNo == cartNo);
            return Task.CompletedTask;
        }
    }
}
