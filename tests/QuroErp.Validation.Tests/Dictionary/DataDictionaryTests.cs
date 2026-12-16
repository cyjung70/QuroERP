using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using QuroErp.Validation.Dictionary;

namespace QuroErp.Validation.Tests.Dictionary;

/// <summary>The data dictionary files and their read API (data-dictionary.md 1, 2).</summary>
public class DataDictionaryTests
{
    [Theory, Trait("Id", "BC-UT-681")]
    [InlineData("Amount", 19, 2)]
    [InlineData("UnitPrice", 19, 4)]
    [InlineData("Quantity", 19, 2)]
    [InlineData("Rate", 9, 2)]
    [InlineData("ExchangeRate", 24, 10)]
    public void Default_HasTheCommonNumericDomains(string name, int precision, int scale)
    {
        var domain = DataDictionary.Default.GetDomain(name);

        domain.IsNumeric.Should().BeTrue();
        domain.Precision.Should().Be(precision);
        domain.Scale.Should().Be(scale);
    }

    [Theory, Trait("Id", "BC-UT-681")]
    [InlineData("Text100", 100)]
    [InlineData("Title200", 200)]
    [InlineData("ItemCode", 18)]
    public void Default_HasTheCommonTextDomains(string name, int length)
    {
        var domain = DataDictionary.Default.GetDomain(name);

        domain.IsText.Should().BeTrue();
        domain.Length.Should().Be(length);
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Default_MapsAColumnAndItsFieldNameToTheDomain()
    {
        DataDictionary.Default.FindColumn("bc_item.item_cd").Should().Be(new DataField("bc_item.item_cd", "itemCode", "ItemCode"));
        DataDictionary.Default.GetFieldDomain("itemCode").Length.Should().Be(18);
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void GetDomain_UnknownName_Throws()
    {
        var act = () => DataDictionary.Default.GetDomain("NoSuchDomain");

        act.Should().Throw<KeyNotFoundException>();
        DataDictionary.Default.TryGetFieldDomain("noSuchField", out _).Should().BeFalse();
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Load_FieldWithUnknownDomain_Throws()
    {
        var act = () => Load("""{ "domains": [] }""", """{ "fields": [ { "column": "t.c", "field": "f", "domain": "Nope" } ] }""");

        act.Should().Throw<InvalidDataException>();
    }

    [Fact, Trait("Id", "BC-UT-681")]
    public void Load_SameFieldNameWithTwoDomains_Throws()
    {
        var act = () => Load(
            """{ "domains": [ { "name": "A", "type": "varchar", "length": 5 }, { "name": "B", "type": "varchar", "length": 9 } ] }""",
            """{ "fields": [ { "column": "t1.c", "field": "f", "domain": "A" }, { "column": "t2.c", "field": "f", "domain": "B" } ] }""");

        act.Should().Throw<InvalidDataException>();
    }

    [Theory, Trait("Id", "BC-UT-681")]
    [InlineData("""{ "name": "A", "type": "numeric", "precision": 5, "scale": 6 }""")]
    [InlineData("""{ "name": "A", "type": "varchar" }""")]
    [InlineData("""{ "name": "A", "type": "text", "length": 5 }""")]
    public void Load_InvalidDomain_Throws(string domain)
    {
        var act = () => Load($$"""{ "domains": [ {{domain}} ] }""", """{ "fields": [] }""");

        act.Should().Throw<InvalidDataException>();
    }

    [Fact, Trait("Id", "CORE-109-T01")]
    public void ValidationProject_ReferencesNoProjectAndNoPackage()
    {
        var csproj = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "QuroErp.Validation", "QuroErp.Validation.csproj"));

        csproj.Descendants("ProjectReference").Should().BeEmpty();
        csproj.Descendants("PackageReference").Should().BeEmpty();
    }

    [Theory, Trait("Id", "CORE-109-T02")]
    [InlineData(ValidationCodes.Required)]
    [InlineData(ValidationCodes.MaxLength)]
    [InlineData(ValidationCodes.Scale)]
    [InlineData(ValidationCodes.CodeNotFound)]
    public void ValidationCode_HasAKoreanAndAnEnglishText(string key)
    {
        Text("SharedResource.resx", key).Should().NotBeNullOrWhiteSpace($"ko needs {key}");
        Text("SharedResource.en.resx", key).Should().NotBeNullOrWhiteSpace($"en needs {key}");
    }

    private static DataDictionary Load(string domains, string fields)
    {
        using var d = new MemoryStream(Encoding.UTF8.GetBytes(domains));
        using var f = new MemoryStream(Encoding.UTF8.GetBytes(fields));
        return DataDictionary.Load(d, f);
    }

    private static string? Text(string file, string key)
    {
        var path = Path.Combine(RepositoryRoot(), "src", "QuroErp.Web", "Resources", file);
        return XDocument.Load(path).Root!.Elements("data")
            .FirstOrDefault(d => (string?)d.Attribute("name") == key)?.Element("value")?.Value;
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "QuroErp.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("QuroErp.slnx was not found.");
    }
}
