using FluentAssertions;

namespace QuroERP.Database.Tests;

/// <summary>TableDocs reads one database-tables.md or the main file plus per-module files (TASK-CORE-086). No database.</summary>
public sealed class TableDocsTests : IDisposable
{
    private const string ListBc = "- [`bc_item`](#bc_item)\n";
    private const string ListMm = "- [`mm_lot`](#mm_lot)\n";
    private const string NewTables = "| 테이블 | 설명 | 모듈 |\n|---|---|---|\n| `fi_journal` | 분개 | FI |\n";

    private const string SectionBc = "## bc_item\n\n| 컬럼 | 타입 | 제약 |\n|---|---|---|\n| `item_id` | bigint | PK, NOT NULL |\n| `item_name` | varchar | |\n";
    private const string SectionMm = "### mm_lot\n\n| 컬럼 | 타입 | 제약 |\n|---|---|---|\n| `lot_no` | varchar | NOT NULL |\n";

    private readonly string root = Path.Combine(Path.GetTempPath(), "table-docs-" + Guid.NewGuid().ToString("N"));

    public TableDocsTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact, Trait("Id", "CORE-086-UT-01")]
    public void Load_OneFileAndModuleFiles_GiveSameTablesAndColumns()
    {
        var single = Folder("single");
        Write(single, "database-tables.md", "## 목록\n\n" + ListBc + ListMm + "\n## 새 테이블 (TO BE에서 추가)\n\n" + NewTables + "\n" + SectionBc + "\n" + SectionMm);

        var split = Folder("split");
        Write(split, "database-tables.md", "## 목록\n\n" + ListBc + "\n" + SectionBc);
        Write(split, Path.Combine("database-tables", "MM.md"), "## 목록\n\n" + ListMm + "\n" + SectionMm);
        Write(split, Path.Combine("database-tables", "FI.md"), "## 새 테이블\n\n" + NewTables);

        var one = TableDocs.Load(single);
        var many = TableDocs.Load(split);

        one.Tables.Should().BeEquivalentTo("bc_item", "mm_lot", "fi_journal");
        many.Tables.Should().BeEquivalentTo(one.Tables);
        foreach (var table in one.Tables)
        {
            many.Columns(table).Should().BeEquivalentTo(one.Columns(table));
        }
        one.Columns("bc_item").Should().BeEquivalentTo(new Dictionary<string, (string, bool)>
        {
            ["item_id"] = ("bigint", true),
            ["item_name"] = ("varchar", false),
        });
        one.Columns("mm_lot")["lot_no"].Should().Be(("varchar", true));
    }

    [Fact, Trait("Id", "CORE-086-UT-02")]
    public void Load_NoModuleFolder_ReadsMainFileOnly()
    {
        var dir = Folder("main");
        Write(dir, "database-tables.md", "## 목록\n\n" + ListBc + "\n" + SectionBc);

        var docs = TableDocs.Load(dir);

        docs.Tables.Should().BeEquivalentTo("bc_item");
        docs.Columns("bc_item").Should().ContainKeys("item_id", "item_name");
        docs.Columns("mm_lot").Should().BeEmpty();
    }

    [Fact, Trait("Id", "CORE-086-UT-03")]
    public void Load_TableListedInTwoFiles_Throws()
    {
        var dir = Folder("dup-list");
        Write(dir, "database-tables.md", "## 목록\n\n" + ListBc);
        Write(dir, Path.Combine("database-tables", "BC.md"), "## 목록\n\n" + ListBc);

        var act = () => TableDocs.Load(dir);

        act.Should().Throw<InvalidOperationException>().WithMessage("*bc_item*database-tables.md*BC.md*");
    }

    [Fact, Trait("Id", "CORE-086-UT-04")]
    public void Load_TableSectionInTwoFiles_Throws()
    {
        var dir = Folder("dup-section");
        Write(dir, "database-tables.md", SectionBc);
        Write(dir, Path.Combine("database-tables", "BC.md"), SectionBc);

        var act = () => TableDocs.Load(dir);

        act.Should().Throw<InvalidOperationException>().WithMessage("*bc_item*database-tables.md*BC.md*");
    }

    [Fact, Trait("Id", "CORE-086-UT-05")]
    public void Default_ReadsRepositoryDocument()
    {
        TableDocs.Default.Tables.Should().Contain(["bc_item", "mm_lot", "sd_cm_clear"]);
        TableDocs.Default.Columns("sd_cm_clear").Should().NotBeEmpty();
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

    private static void Write(string dir, string file, string content)
    {
        var path = Path.Combine(dir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
