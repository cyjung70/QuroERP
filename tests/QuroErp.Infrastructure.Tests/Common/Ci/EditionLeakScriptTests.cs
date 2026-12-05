using System.Diagnostics;
using FluentAssertions;

namespace QuroErp.Infrastructure.Tests.Common.Ci;

/// <summary>
/// scripts/check-edition-leak.ps1 (TASK-CORE-085): each test runs the script with pwsh on a throwaway git repository. The
/// patterns are made-up words; the real ones are only in the CI repository variable.
/// </summary>
public sealed class EditionLeakScriptTests : IDisposable
{
    private const string Pattern = "Zorblax[0-9]+";

    private readonly string _repo = Directory.CreateTempSubdirectory("quro-leak-").FullName;

    public EditionLeakScriptTests()
    {
        Git("init", "--quiet");
        Git("config", "user.name", "test");
        Git("config", "user.email", "test@example.invalid");
        Git("config", "commit.gpgsign", "false");
        Commit("readme.md", "Community only\n", "Add readme");
    }

    [Fact, Trait("Id", "CORE-085-T01")]
    public void AFileWithAPattern_Fails_AndNamesThePlaceButNotTheText()
    {
        Commit("docs/notes.md", "line one\nsee Zorblax42 here\n", "Add notes");

        var (exit, output) = Run($"other\n{Pattern}");

        exit.Should().Be(1);
        output.Should().Contain("docs/notes.md:2: matches pattern #2");
        output.Should().NotContain("Zorblax");
    }

    [Fact, Trait("Id", "CORE-085-T02")]
    public void NoMatch_Passes()
    {
        var (exit, output) = Run(Pattern);

        exit.Should().Be(0);
        output.Should().Contain("Edition leak check passed");
    }

    [Fact, Trait("Id", "CORE-085-T03")]
    public void ACommitMessageWithAPattern_FailsWhenTheRangeIsGiven()
    {
        var first = Git("rev-parse", "HEAD").Trim();
        Commit("src/a.txt", "clean\n", "Prepare Zorblax7 support");
        Commit("src/a.txt", "clean again\n", "Rename it");

        var (withRange, output) = Run(Pattern, $"{first}..HEAD");
        var (withoutRange, _) = Run(Pattern);

        withRange.Should().Be(1);
        output.Should().MatchRegex("commit [0-9a-f]{12}: message matches pattern #1");
        output.Should().NotContain("Zorblax");
        withoutRange.Should().Be(0);
    }

    [Fact, Trait("Id", "CORE-085-T04")]
    public void AFilePath_AndAnUntrackedFile()
    {
        Commit("src/Zorblax9Module.cs", "class X {}\n", "Add module");
        File.WriteAllText(Path.Combine(_repo, "untracked.md"), "Zorblax1\n");

        var (exit, output) = Run(Pattern);

        exit.Should().Be(1);
        output.Should().Contain(": file path matches pattern #1");
        output.Should().NotContain("untracked.md");
    }

    [Fact, Trait("Id", "CORE-085-T05")]
    public void NoPatterns_WarnsAndPasses_AndABadPattern_Fails()
    {
        Commit("docs/notes.md", "Zorblax42\n", "Add notes");

        var (empty, warning) = Run(" \n");
        var (bad, error) = Run($"{Pattern}\n(unclosed");

        empty.Should().Be(0);
        warning.Should().Contain("::warning::");
        bad.Should().Be(1);
        error.Should().Contain("pattern #2 is not a valid regular expression");
        error.Should().NotContain("unclosed");
    }

    public void Dispose()
    {
        // git marks its objects read-only, which Directory.Delete refuses on Windows
        foreach (var file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_repo, recursive: true);
    }

    private void Commit(string path, string content, string message)
    {
        var full = Path.Combine(_repo, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        Git("add", path);
        Git("commit", "--quiet", "-m", message);
    }

    private string Git(params string[] arguments)
    {
        var (exit, output) = Execute("git", ["-C", _repo, .. arguments], patterns: null);
        exit.Should().Be(0, output);
        return output;
    }

    private (int Exit, string Output) Run(string patterns, string? range = null)
    {
        string[] arguments = ["-NoProfile", "-NonInteractive", "-File", Script, "-Root", _repo];
        return Execute("pwsh", range is null ? arguments : [.. arguments, "-CommitRange", range], patterns);
    }

    private static (int Exit, string Output) Execute(string program, IEnumerable<string> arguments, string? patterns)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        // The host's own patterns, when a developer has them set, must not leak into the test
        start.Environment.Remove("EDITION_LEAK_PATTERNS");
        if (patterns is not null)
        {
            start.Environment["EDITION_LEAK_PATTERNS"] = patterns;
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }

    private static string Script { get; } = FindScript();

    private static string FindScript()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var script = Path.Combine(dir.FullName, "scripts", "check-edition-leak.ps1");
            if (File.Exists(script))
            {
                return script;
            }
        }

        throw new FileNotFoundException("scripts/check-edition-leak.ps1 was not found above the test output folder.");
    }
}
