using System.Globalization;
using ClosedXML.Excel;
using Dapper;
using FluentAssertions;
using Npgsql;
using QuroErp.Application.Bc.Localization;
using QuroErp.Application.Bc.SetItems;
using QuroErp.Application.Common.Auth;
using QuroErp.Application.Common.Persistence;
using QuroErp.Contracts.Bc.SetItems;
using QuroErp.Infrastructure.Reports;
using QuroErp.Infrastructure.Reports.Bc;
using QuroErp.Infrastructure.Tests.Common.Auth;
using QuroErp.Infrastructure.Tests.Common.Persistence;

namespace QuroErp.Infrastructure.Tests.Bc.SetItems;

/// <summary>
/// SetItemDownloadService with the Dapper repository on real PostgreSQL (BC-UC-018, SD-BR-510). Each test makes its own items with a
/// key that no other test's codes start with.
/// </summary>
[Collection(SetItemSchemaDefinition.Name)]
public class SetItemDownloadServiceTests(AuthSchemaFixture db)
{
    private static readonly CancellationToken None = CancellationToken.None;

    private SetItemDownloadService ServiceOf(ICompanyContext company) => new(
        db.Get<ISetItemRepository>(), db.Get<ILocalizationRepository>(), new SetItemDownloadDocument(new ExcelWriter()),
        db.Get<IUnitOfWorkFactory>(), company);

    private SetItemDownloadService Service => ServiceOf(db.Company);

    [DatabaseFact, Trait("Id", "BC-UC-018-T01"), Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public async Task Search_ByTheSetCodeStart_ListsKitAndSetComponentsOnly_WithTheComponentUnit()
    {
        var m = await MastersAsync();

        var page = await Service.SearchAsync(new SetComponentSearchQuery { ItemCd = " " + m.Key.ToLowerInvariant() + "-" }, None);

        page.Rows.Select(r => r.SetItemCd).Distinct().Should().Equal(m.Kit, m.Set);
        page.Rows.Should().ContainEquivalentOf(new SetComponentListRowDto(m.Kit, 1, m.Bolt, "Bolt", "EA", 2m));
        page.Rows.Single(r => r.ItemCd == m.Nut).Unit.Should().Be("BOX");
        page.Total.Should().Be(4);
        (await Service.SearchAsync(new SetComponentSearchQuery { ItemCd = m.Key + "-%" }, None)).Rows.Should().BeEmpty();
        (await Service.SearchAsync(new SetComponentSearchQuery { ItemCd = "NO-SUCH-SET-" + m.Key }, None))
            .Should().BeEquivalentTo(new SetComponentListDto([], 0));
    }

    [DatabaseFact, Trait("Id", "BC-UC-018-T02"), Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public async Task Search_IsInSetThenSequenceOrder_APageAtATime()
    {
        var m = await MastersAsync();
        var query = new SetComponentSearchQuery { ItemCd = m.Key + "-", Size = 3 };

        var first = await Service.SearchAsync(query, None);
        var second = await Service.SearchAsync(new SetComponentSearchQuery { ItemCd = query.ItemCd, Size = 3, Page = 2 }, None);

        first.Rows.Concat(second.Rows).Select(r => (r.SetItemCd, r.Seq, r.ItemCd))
            .Should().Equal((m.Kit, 1, m.Bolt), (m.Kit, 2, m.Nut), (m.Set, 1, m.Washer), (m.Set, 2, m.Bolt));
        (first.Total, second.Total, second.Rows.Count).Should().Be((4, 4, 1));
    }

    [DatabaseFact, Trait("Id", "BC-UC-018-T03"), Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public async Task Excel_HasEveryRowOfTheConditions_WhateverThePage()
    {
        var m = await MastersAsync();

        var file = await Service.ExcelAsync(new SetComponentSearchQuery { ItemCd = m.Key + "-", Page = 2, Size = 1 }, new CultureInfo("en"), None);

        file.FileName.Should().EndWith(".xlsx");
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = workbook.Worksheets.Single();
        sheet.Cell(1, 2).GetString().Should().Be(m.Key + "-");
        var header = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "Set");
        Enumerable.Range(1, 6).Select(i => header.Cell(i).GetString()).Should().Equal("Set", "Seq", "Item", "Item Name", "Unit", "Qty");
        sheet.RowsUsed().Where(r => r.RowNumber() > header.RowNumber())
            .Select(r => (r.Cell(1).GetString(), r.Cell(2).GetValue<int>(), r.Cell(3).GetString(), r.Cell(5).GetString(), r.Cell(6).GetValue<decimal>()))
            .Should().Equal((m.Kit, 1, m.Bolt, "EA", 2m), (m.Kit, 2, m.Nut, "BOX", 1.5m), (m.Set, 1, m.Washer, "EA", 3m), (m.Set, 2, m.Bolt, "EA", 1m));
    }

    [DatabaseFact, Trait("Id", "SD-UT-510"), Trait("Rule", "SD-BR-510")]
    public async Task AnotherCompany_DoesNotSeeTheSets()
    {
        var m = await MastersAsync();

        var page = await ServiceOf(new FixedCompany(await OtherCompanyAsync())).SearchAsync(new SetComponentSearchQuery { ItemCd = m.Key + "-" }, None);

        page.Should().BeEquivalentTo(new SetComponentListDto([], 0));
    }

    private sealed record Masters(string Key, string Kit, string Set, string Inventory, string Bolt, string Nut, string Washer);

    // In one key: a Kit, a Set, an Inventory item with an sd_bom row (left over from before SD-BR-501) and three components.
    // A Kit of another key holds the same component and must not show up.
    private async Task<Masters> MastersAsync()
    {
        var key = "D" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        // Set codes sort Kit ("-A") before Set ("-B"); seq order differs from insert order
        var m = new Masters(key, key + "-A", key + "-B", key + "-C", "P" + key + "1", "P" + key + "2", "P" + key + "3");
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.ExecuteAsync(
            """
            INSERT INTO bc_item (item_cd, item_name, type, unit, valid_flag, lot_managed, created_by, updated_by) VALUES
                (@Kit, 'Kit', 'KIT', 'EA', 'Y', false, 't', 't'),
                (@Set, 'Set', 'SET', 'EA', 'N', false, 't', 't'),
                (@Inventory, 'Not a set', 'INVENTORY', 'EA', 'Y', false, 't', 't'),
                (@Other, 'Other kit', 'KIT', 'EA', 'Y', false, 't', 't'),
                (@Bolt, 'Bolt', 'INVENTORY', 'EA', 'Y', false, 't', 't'),
                (@Nut, 'Nut', 'INVENTORY', 'BOX', 'Y', false, 't', 't'),
                (@Washer, 'Washer', 'INVENTORY', 'EA', 'Y', false, 't', 't');
            INSERT INTO sd_bom (parent_item_id, seq, child_item_id, child_qty, created_by, updated_by)
            SELECT p.id, v.seq, c.id, v.qty, 't', 't'
            FROM (VALUES (@Set, 2, @Bolt, 1.0), (@Kit, 2, @Nut, 1.5), (@Set, 1, @Washer, 3.0), (@Kit, 1, @Bolt, 2.0),
                         (@Inventory, 1, @Bolt, 1.0), (@Other, 1, @Bolt, 1.0)) AS v(parent, seq, child, qty)
            JOIN bc_item p ON p.item_cd = v.parent
            JOIN bc_item c ON c.item_cd = v.child
            """,
            new { m.Kit, m.Set, m.Inventory, Other = "X" + key, m.Bolt, m.Nut, m.Washer });
        return m;
    }

    // A second company, committed like the service's own reads; the items of MastersAsync belong to the fixture company
    private async Task<long> OtherCompanyAsync()
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        return await connection.QuerySingleAsync<long>(
            """
            INSERT INTO bc_company (company_code, name, country_code, base_currency_code, default_lang_code, time_zone, tax_calc_mode,
                                    created_by, updated_by)
            VALUES (@Code, 'Other company ' || @Code, 'US', 'USD', 'en', 'America/New_York', 'DOCUMENT', 't', 't') RETURNING id
            """,
            new { Code = "OC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() });
    }

    private sealed class FixedCompany(long companyId) : ICompanyContext
    {
        public long CompanyId { get; } = companyId;
    }
}
