using System.Data;
using FluentAssertions;
using QuroErp.Application.Bc.Items;
using QuroErp.Application.Common;
using QuroErp.Application.Tests.Common;
using QuroErp.Application.Tests.Common.Auth;
using QuroErp.Contracts.Bc.Items;
using QuroErp.Domain.Bc.Items;

namespace QuroErp.Application.Tests.Bc.Items;

/// <summary>The alternate item list (BC-UC-021, SD-BR-608, SD-BR-602) with fake storage.</summary>
public class AlternateItemListServiceTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly FakeItems _items = new();
    private readonly AlternateItemListService _service;

    public AlternateItemListServiceTests() =>
        _service = new AlternateItemListService(_items, new FakeUnitOfWorkFactory(), new FixedCompanyContext(7));

    [Fact, Trait("Id", "BC-UC-021-T01"), Trait("Id", "BC-UC-021-T02"), Trait("Rule", "SD-BR-608")]
    public async Task Get_LeavesOutTheCleanCurrentItemGroup_AndMapsRAndGColumns()
    {
        var rows = await _service.GetAsync(5, " a1 ", None);

        rows.Should().Equal(new AlternateItemListRowDto("B1", "PART", "B1", 10m, 7.5m, "B1G", 12m, 3m, true));
        _items.Calls.Should().Equal((5L, 7L));
    }

    [Fact, Trait("Id", "BC-UC-021"), Trait("Rule", "SD-BR-608")]
    public async Task Get_AGroupWithoutItems_IsEmpty()
    {
        (await _service.GetAsync(6, null, None)).Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UC-021-T04"), Trait("Rule", "SD-BR-608")]
    public async Task Get_AGroupNotInTheCompany_IsNotFoundCommonE006_WithoutReadingItems()
    {
        var act = () => _service.GetAsync(8, null, None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("Common-E-006");
        _items.Exists.Should().Equal((8L, 7L));
        _items.Calls.Should().BeEmpty();
    }

    private sealed class FakeItems : IAlternateItemListRepository
    {
        public List<(long Id, long CompanyId)> Calls { get; } = [];

        public List<(long Id, long CompanyId)> Exists { get; } = [];

        // Groups 5 and 6 exist in company 7
        public Task<bool> GroupExistsAsync(long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Exists.Add((alternateItemGroupId, companyId));
            return Task.FromResult(companyId == 7 && alternateItemGroupId is 5 or 6);
        }

        public Task<IReadOnlyList<AlternateListItem>> FindItemsAsync(
            long alternateItemGroupId, long companyId, IDbTransaction transaction, CancellationToken cancellationToken)
        {
            Calls.Add((alternateItemGroupId, companyId));
            IReadOnlyList<AlternateListItem> items = alternateItemGroupId == 5
                ?
                [
                    new("A1", "A1", "PART", "R", "Y", 9m, 1m),
                    new("B1", "B1G", "PART", "G", "Y", 12m, 3m),
                    new("B1", "B1", "PART", "R", "Y", 10m, 7.5m),
                ]
                : [];
            return Task.FromResult(items);
        }
    }
}
