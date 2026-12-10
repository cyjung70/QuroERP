using System.Text.RegularExpressions;
using FluentAssertions;

namespace QuroERP.Database.Tests;

/// <summary>스크립트 파일 이름·번호대 규칙 (database.md "마이그레이션"). DB 없이 돈다.</summary>
public partial class ScriptTests
{
    private static readonly string[] Folders = ["Schema", "Seed", "Demo"];

    [Theory, Trait("Id", "DB-T01")]
    [InlineData("Schema")]
    [InlineData("Seed")]
    public void ScriptNames_FollowNamingRule(string folder)
    {
        DatabaseMigrator.ScriptNames(folder).Should().NotBeEmpty()
            .And.OnlyContain(name => ScriptName().IsMatch(name));
    }

    [Fact, Trait("Id", "DB-T02")]
    public void SchemaScripts_AreBelow0500_AndSeedScriptsFrom0500()
    {
        DatabaseMigrator.ScriptNames("Schema").Select(Number).Should().OnlyContain(n => n >= 1 && n < 500);
        DatabaseMigrator.ScriptNames("Seed").Select(Number).Should().OnlyContain(n => n >= 500);
    }

    // Applied scripts that share a number. A database has applied both under these names, so neither can be renamed.
    private static readonly string[] AppliedDuplicates =
    [
        "0744_seed_company_menu_code_all_companies.sql",
        "0744_seed_sys_menu_stock_count.sql",
    ];

    [Fact, Trait("Id", "DB-T03")]
    public void ScriptNumbers_AreUnique()
    {
        var names = Folders.SelectMany(DatabaseMigrator.ScriptNames).ToList();
        var numbers = names.Except(AppliedDuplicates.Skip(1)).Select(Number);

        names.Should().Contain(AppliedDuplicates);
        numbers.Should().OnlyHaveUniqueItems();
    }

    private static int Number(string name) => int.Parse(name[..4], System.Globalization.CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\d{4}_[a-z0-9_]+\.sql$")]
    private static partial Regex ScriptName();
}
