using System.Text.RegularExpressions;

namespace QuroERP.Database.Tests;

/// <summary>
/// Table definitions read from docs/architecture/database-tables.md and the per-module files in
/// docs/architecture/database-tables/*.md (database.md). A table may be defined in only one file.
/// </summary>
public sealed partial class TableDocs
{
    private const string MainFile = "database-tables.md";
    private const string ModuleFolder = "database-tables";

    private static readonly Lazy<TableDocs> Repository = new(() => Load(Path.Combine(RepositoryRoot(), "docs", "architecture")));

    private readonly Dictionary<string, Dictionary<string, (string Type, bool NotNull)>> sections;

    private TableDocs(IReadOnlyCollection<string> tables, Dictionary<string, Dictionary<string, (string Type, bool NotNull)>> sections)
    {
        Tables = tables;
        this.sections = sections;
    }

    /// <summary>Table definitions of this repository.</summary>
    public static TableDocs Default => Repository.Value;

    /// <summary>Table names from the "목록" list and the "새 테이블" table of every file.</summary>
    public IReadOnlyCollection<string> Tables { get; }

    /// <summary>Type and NOT NULL of each column in the table's <c>## table</c> section. Empty when there is no section.</summary>
    public IReadOnlyDictionary<string, (string Type, bool NotNull)> Columns(string table) =>
        sections.TryGetValue(table, out var columns) ? columns : new Dictionary<string, (string Type, bool NotNull)>();

    /// <summary>Reads database-tables.md and, when the folder exists, database-tables/*.md in <paramref name="architectureDir"/>.</summary>
    public static TableDocs Load(string architectureDir)
    {
        var files = new List<string> { Path.Combine(architectureDir, MainFile) };
        var moduleDir = Path.Combine(architectureDir, ModuleFolder);
        if (Directory.Exists(moduleDir))
        {
            files.AddRange(Directory.GetFiles(moduleDir, "*.md").Order(StringComparer.Ordinal));
        }

        var tableFile = new Dictionary<string, string>();
        var sectionFile = new Dictionary<string, string>();
        var sections = new Dictionary<string, Dictionary<string, (string Type, bool NotNull)>>();
        foreach (var file in files)
        {
            var doc = File.ReadAllText(file);
            var name = Path.GetFileName(file);

            var tables = ListedTable().Matches(doc).Concat(NewTableRow().Matches(doc)).Select(m => m.Groups[1].Value).Distinct();
            foreach (var table in tables)
            {
                if (!tableFile.TryAdd(table, name))
                {
                    throw new InvalidOperationException($"Table {table} is listed in both {tableFile[table]} and {name}.");
                }
            }

            foreach (Match section in Section().Matches(doc))
            {
                var table = section.Groups[1].Value;
                if (!sectionFile.TryAdd(table, name))
                {
                    throw new InvalidOperationException($"Table {table} is defined in both {sectionFile[table]} and {name}.");
                }
                sections[table] = ColumnRow().Matches(section.Groups[2].Value).ToDictionary(
                    m => m.Groups[1].Value,
                    m => (m.Groups[2].Value.Trim(), m.Groups[3].Value.Contains("NOT NULL", StringComparison.Ordinal)));
            }
        }

        return new TableDocs(tableFile.Keys.ToList(), sections);
    }

    /// <summary>Folder that holds QuroErp.slnx.</summary>
    public static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuroErp.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("QuroErp.slnx was not found.");
    }

    [GeneratedRegex(@"^- \[`(\w+)`\]", RegexOptions.Multiline)]
    private static partial Regex ListedTable();

    [GeneratedRegex(@"^\| `(\w+)` \| [^|]+ \| (?:BA|BC|MM|SD|FI|PP|CO) \|", RegexOptions.Multiline)]
    private static partial Regex NewTableRow();

    [GeneratedRegex(@"^#{2,3} ([a-z0-9_]+)\s*$(.*?)(?=^#{2,3} |\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Section();

    [GeneratedRegex(@"^\| `([a-z0-9_]+)` \| ([^|]+)\|([^|]*)\|", RegexOptions.Multiline)]
    private static partial Regex ColumnRow();
}
