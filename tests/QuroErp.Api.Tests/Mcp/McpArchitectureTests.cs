using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using QuroErp.Api.Mcp;

namespace QuroErp.Api.Tests.Mcp;

/// <summary>
/// MCP tools read data only through the REST API (BC-BR-692): nothing in the <c>QuroErp.Api.Mcp</c> namespace references
/// Application, Infrastructure (repositories) or Dapper — neither in member signatures nor in the source files.
/// </summary>
public partial class McpArchitectureTests
{
    private static readonly string[] ForbiddenAssemblies = ["QuroErp.Application", "QuroErp.Infrastructure", "Dapper"];

    [Fact, Trait("Id", "BC-UT-692"), Trait("Rule", "BC-BR-692")]
    public void McpTypes_DoNotUseApplicationInfrastructureOrDapperTypes()
    {
        var mcpTypes = typeof(McpOptions).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("QuroErp.Api.Mcp", StringComparison.Ordinal) == true)
            .ToList();

        mcpTypes.Should().NotBeEmpty();
        var offending = mcpTypes.SelectMany(t => UsedTypes(t).Select(used => (Owner: t, Used: used)))
            .Where(p => ForbiddenAssemblies.Contains(p.Used.Assembly.GetName().Name))
            .Select(p => $"{p.Owner.FullName} -> {p.Used.FullName}")
            .Distinct()
            .ToList();
        offending.Should().BeEmpty();
    }

    [Fact, Trait("Id", "BC-UT-692"), Trait("Rule", "BC-BR-692")]
    public void McpSources_DoNotNameApplicationInfrastructureOrDapper()
    {
        var folder = Path.Combine(RepositoryRoot(), "src", "QuroErp.Api", "Mcp");

        var offending = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadAllLines(file).Select((line, i) => (file, line, i)))
            .Where(x => ForbiddenName().IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.file)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        offending.Should().BeEmpty();
    }

    [GeneratedRegex(@"\b(QuroErp\.Application|QuroErp\.Infrastructure|Dapper)\b|\bI\w+Repository\b|\bIUnitOfWork\w*\b")]
    private static partial Regex ForbiddenName();

    private static IEnumerable<Type> UsedTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var types = new List<Type?> { type.BaseType };
        types.AddRange(type.GetInterfaces());
        types.AddRange(type.GetFields(all).Select(f => f.FieldType));
        types.AddRange(type.GetProperties(all).Select(p => p.PropertyType));
        foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
        {
            types.AddRange(method.GetParameters().Select(p => p.ParameterType));
            if (method is MethodInfo info)
            {
                types.Add(info.ReturnType);
            }
        }
        return types.OfType<Type>().SelectMany(Expand);
    }

    private static IEnumerable<Type> Expand(Type type)
    {
        var element = type.HasElementType ? type.GetElementType()! : type;
        yield return element;
        if (element.IsGenericType)
        {
            foreach (var argument in element.GetGenericArguments().SelectMany(Expand))
            {
                yield return argument;
            }
        }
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
