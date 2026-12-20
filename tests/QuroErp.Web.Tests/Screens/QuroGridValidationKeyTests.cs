using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Xml.Linq;
using FluentAssertions;
using Quro.Grid.Data;

namespace QuroErp.Web.Tests.Screens;

/// <summary>
/// QuroGrid 0.6.0-alpha.1: Validate() also checks the column MaxLength and Scale, and every validation message reaches the user
/// through a resource key in both languages (TASK-CORE-126, qurogrid-integration.md 6).
/// </summary>
public class QuroGridValidationKeyTests
{
    public static TheoryData<string> ValidationKeyValues()
    {
        var data = new TheoryData<string>();
        foreach (var field in typeof(ValidationKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
                     .Where(f => f.IsLiteral && f.FieldType == typeof(string)))
        {
            data.Add((string)field.GetRawConstantValue()!);
        }
        return data;
    }

    [Theory, Trait("Id", "CORE-126-WT-01")]
    [MemberData(nameof(ValidationKeyValues))]
    public void EveryPackageValidationKey_HasAKoreanAndAnEnglishText(string key)
    {
        Text("SharedResource.resx", key).Should().NotBeNullOrWhiteSpace($"ko needs {key}");
        Text("SharedResource.en.resx", key).Should().NotBeNullOrWhiteSpace($"en needs {key}");
    }

    [Fact, Trait("Id", "CORE-126-WT-02")]
    public void Validate_ReportsATextLongerThanTheColumnMaxLength()
    {
        var set = new QuroDataSet<Row>();
        set.AddRow(new Row { Code = "TOO-LONG" }, null);

        var result = set.Validate();

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.MessageKey == ValidationKeys.MaxLength);
    }

    [Fact, Trait("Id", "CORE-126-WT-02")]
    public void Validate_PassesATextWithinTheColumnMaxLength()
    {
        var set = new QuroDataSet<Row>();
        set.AddRow(new Row { Code = "OK" }, null);

        set.Validate().IsValid.Should().BeTrue();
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

    private sealed class Row
    {
        [MaxLength(4)]
        public string? Code { get; set; }
    }
}
