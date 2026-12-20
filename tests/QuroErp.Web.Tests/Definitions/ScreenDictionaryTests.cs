using System.Globalization;
using FluentAssertions;
using Quro.Grid.Definition;
using QuroErp.Web.Common;
using QuroErp.Validation.Dictionary;

namespace QuroErp.Web.Tests.Definitions;

/// <summary>
/// The field lengths and decimal places of the screen definitions are the data dictionary values (BC-BR-684,
/// data-dictionary.md 3). A form text field of a dictionary field has <c>max</c> = the domain length; a number column (screen
/// grid or lookup) of a dictionary field has <c>fmt</c> = <c>N</c> + the domain scale. Pages may change the format at run time
/// to the localization decimals (BC-BR-426). Run with <c>dotnet test --filter Category=ScreenDefinition</c>.
/// </summary>
[Trait("Category", "ScreenDefinition")]
public class ScreenDictionaryTests
{
    [Fact, Trait("Id", "BC-UT-684")]
    public void EveryDefinition_MatchesTheDataDictionary()
    {
        var definitions = ScreenDefinitions.Shared;
        var screens = Files("*.screen.toon").Select(definitions.Get);
        var lookups = Files("*.lookup.toon").Select(definitions.Lookup);

        var mismatches = screens.SelectMany(s => Mismatches(s, DataDictionary.Default))
            .Concat(lookups.SelectMany(l => Mismatches(l, DataDictionary.Default)))
            .ToList();

        string.Join(Environment.NewLine, mismatches).Should().BeEmpty(
            "the .toon field max and decimal places come from the data dictionary (BC-BR-684)");
    }

    [Theory, Trait("Id", "BC-UT-684")]
    [InlineData("itemCd,Samples.Code,text,opt,20", "samples.item.multi itemCd: max 20, dictionary 18")]
    [InlineData("remarks,Samples.Name,textarea,opt,\"\"", "samples.item.multi remarks: max -, dictionary 200")]
    public void Mismatches_TextFieldMaxNotTheDomainLength_ReportsIt(string field, string expected)
    {
        var screen = Screen(field, "seq,Samples.Code,number,50,false,false,N0");

        Mismatches(screen, DataDictionary.Default).Should().Equal(expected);
    }

    [Theory, Trait("Id", "BC-UT-684")]
    [InlineData("soPrc,Samples.Code,number,90,true,false,N2", "samples.item.multi soPrc: fmt N2, dictionary N4")]
    [InlineData("soQty,Samples.Code,number,90,true,false,\"\"", "samples.item.multi soQty: fmt -, dictionary N2")]
    public void Mismatches_NumberColumnFormatNotTheDomainScale_ReportsIt(string column, string expected)
    {
        var screen = Screen("itemCd,Samples.Code,text,opt,18", column);

        Mismatches(screen, DataDictionary.Default).Should().Equal(expected);
    }

    [Fact, Trait("Id", "BC-UT-684")]
    public void Mismatches_DictionaryValuesAndFieldsNotInTheDictionary_Pass()
    {
        var screen = Screen("itemCd,Samples.Code,text,opt,18", "soPrc,Samples.Code,number,90,true,false,N4");

        Mismatches(screen, DataDictionary.Default).Should().BeEmpty();
    }

    /// <summary>Returns one line per field of <paramref name="screen"/> whose max or decimal places differ from the dictionary.</summary>
    internal static IEnumerable<string> Mismatches(ScreenDef screen, DataDictionary dictionary)
    {
        foreach (var field in screen.Form?.Fields ?? [])
        {
            if (field.Type is FieldType.Text or FieldType.Textarea
                && dictionary.TryGetFieldDomain(field.Id, out var domain) && domain.IsText && field.Max != domain.Length)
            {
                yield return $"{screen.Id} {field.Id}: max {Text(field.Max)}, dictionary {domain.Length}";
            }
        }
        foreach (var column in screen.Grids.SelectMany(g => g.Columns))
        {
            if (FormatMismatch(screen.Id, column.Id, column.Type, column.Fmt, dictionary) is { } mismatch)
            {
                yield return mismatch;
            }
        }
    }

    internal static IEnumerable<string> Mismatches(LookupDef lookup, DataDictionary dictionary) =>
        lookup.Columns.Select(c => FormatMismatch(lookup.Id, c.Id, c.Type, c.Fmt, dictionary)).OfType<string>();

    private static string? FormatMismatch(string owner, string id, ColumnType type, string? fmt, DataDictionary dictionary)
    {
        if (type is not (ColumnType.Number or ColumnType.Money)
            || !dictionary.TryGetFieldDomain(id, out var domain) || !domain.IsNumeric)
        {
            return null;
        }
        var expected = "N" + domain.Scale!.Value.ToString(CultureInfo.InvariantCulture);
        return string.Equals(fmt, expected, StringComparison.Ordinal)
            ? null
            : $"{owner} {id}: fmt {(string.IsNullOrEmpty(fmt) ? "-" : fmt)}, dictionary {expected}";
    }

    private static string Text(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "-";

    // A screen with one form field (id,label,type,mode,max) and one grid column (id,label,type,width,edit,req,fmt)
    private static ScreenDef Screen(string field, string column)
    {
        var text = $$"""
            screen:
              id: samples.item.multi
              module: SAMPLES
              title: Samples.Multi.Title
              version: 1
              api: /api/samples/items
              key: id
              layout: form-grid
              perm:
                read: SAMPLES.Read
                write: SAMPLES.Write
            toolbar[2]: query,save
            form:
              cols: 1
              fields[2]{id,label,type,mode,max,case,default,source,span,on}:
                id,"",hidden,ro,"","","","",0,""
                {{field}},"","","",1,""
            grids[1]:
              - id: items
                bind: items
                rowKey: id
                columns[1]{id,label,type,width,edit,req,fmt,lookup,sum,hidden}:
                  {{column}},"",false,false
            """;
        var definitions = ScreenDefinitions.Load(
            [("screens/samples/samples.item.multi.screen.toon", text)],
            (screens, lookups) => new ErpDefinitionCatalog(
                ErpDefinitionCatalog.SharedResourceKeys(), ScreenDefinitions.CodeMajorsOf(screens), lookups.Select(l => l.Id).ToHashSet(),
                new HashSet<string>(), ErpDefinitionCatalog.KnownPermissions));
        return definitions.Get("samples.item.multi");
    }

    private static IEnumerable<string> Files(string pattern) =>
        Directory.GetFiles(DefinitionsFolder(), pattern, SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(f)[..^(pattern.Length - 1)]);

    private static string DefinitionsFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuroErp.slnx")))
        {
            dir = dir.Parent;
        }
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("QuroErp.slnx was not found."),
            "src", "QuroErp.Web", "Definitions");
    }
}
