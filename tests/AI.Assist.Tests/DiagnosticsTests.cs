using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The problems of the code a session holds. The project deliberately declares an error and a warning,
/// because an answer over clean code would prove nothing about what it reports.
/// </summary>
public class DiagnosticsTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public class Broken\n"
        + "    {\n"
        + "        public int Missing()\n"
        + "        {\n"
        + "            return Undeclared;\n"
        + "        }\n"
        + "\n"
        + "        public int Unused()\n"
        + "        {\n"
        + "            int never = 1;\n"
        + "            return 0;\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private readonly System.Collections.Generic.List<TemporaryDirectory> _directories = new();

    [Fact]
    public void ShouldReportTheErrorWithItsFileAndSpan()
    {
        var query = Loaded();

        var result = query.Diagnostics(null, 50);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Errors.ShouldBeGreaterThan(0);

        var error = result.Diagnostics.First(diagnostic => diagnostic.Severity == "error");
        error.Id.ShouldBe("CS0103");
        error.File.ShouldBe("Broken.cs");

        // The span points at the use and not at the whole file, and the text is the line itself, so a
        // reader can act on the answer without opening the file.
        error.Span.ShouldMatch(@"^\d+:\d+-\d+:\d+$");
        error.Text.ShouldBe("return Undeclared;");
        error.Project.ShouldBe("Broken");
    }

    [Fact]
    public void ShouldPutAnErrorBeforeAWarning()
    {
        var query = Loaded();

        var result = query.Diagnostics(null, 50);

        // A reader fixes what stops the build before what merely annoys it, so the order of the answer
        // is the order of the work, not the order the compiler happened to produce.
        result.Diagnostics[0].Severity.ShouldBe("error");
        var severities = result.Diagnostics.Select(diagnostic => diagnostic.Severity).ToList();
        severities.ShouldBe(severities.OrderBy(severity => severity == "error" ? 0 : severity == "warning" ? 1 : 2));
    }

    [Fact]
    public void ShouldSayThatAnalyzersWereNotRun()
    {
        var query = Loaded();

        var result = query.Diagnostics(null, 50);

        // An empty or short list must not read as "this project is clean": a session compiles and runs no
        // analyzer, and the answer has to say what it covered.
        result.Reason.ShouldContain("analyzer");
        result.Reason.ShouldNotContain("no problems");
    }

    [Fact]
    public void ShouldPageTheDiagnostics()
    {
        var query = Loaded();
        var all = query.Diagnostics(null, 200);

        var first = query.Diagnostics(null, 1);
        var second = query.Diagnostics(null, 1, first.NextCursor);

        first.Diagnostics.Length.ShouldBe(1);
        first.Count.ShouldBe(all.Count);
        first.Truncated.ShouldBe(all.Count > 1);
        second.Diagnostics[0].Id.ShouldBe(all.Diagnostics[1].Id);
    }

    [Fact]
    public void ShouldCountEveryErrorAndNotOnlyThePage()
    {
        var query = Loaded();

        var page = query.Diagnostics(null, 1);
        var all = query.Diagnostics(null, 200);

        // A caller that reads only the counts must still learn how bad the project is, so the totals
        // describe the whole set rather than the page.
        page.Errors.ShouldBe(all.Errors);
        page.Count.ShouldBe(all.Count);
    }

    [Fact]
    public void ShouldNarrowToTheNamedProjectAndSayWhenNoneMatches()
    {
        var query = Loaded();

        query.Diagnostics("Broken", 50).Diagnostics.ShouldNotBeEmpty();

        var none = query.Diagnostics("NoSuchProject", 50);
        none.Tier.ShouldBe(SessionTiers.Map);
        none.Reason.ShouldContain("NoSuchProject");
        none.Diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldSayThatNoDiagnosticIsKnownWithoutALoadedProject()
    {
        var directory = new TemporaryDirectory("Broken", Source, _directories);
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new FailingQuery());
        var query = new SymbolQuery(services, session, new MapIndex(directory.Root, services));

        var result = query.Diagnostics(null, 50);

        // A map describes declarations, not errors, so the answer names that limit instead of returning
        // an empty list that would read as a build that passed.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
    }

    private ISymbolQuery Loaded()
    {
        var directory = new TemporaryDirectory("Broken", Source, _directories);
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Broken", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return new SymbolQuery(services, session, new MapIndex(directory.Root, services));
    }

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            directory.Dispose();
        }

        _directories.Clear();
    }

    /// <summary>The answer of a build that could not compile, so a session falls back to the map.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }

    /// <summary>One project of one source file, removed when the test class is done with it.</summary>
    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory(string name, string source, System.Collections.Generic.List<TemporaryDirectory> owner)
        {
            owner.Add(this);
            Root = Path.Combine(Path.GetTempPath(), "ai-assist-diagnostics-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            File.WriteAllText(
                Path.Combine(Root, name + ".csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
                + "  <PropertyGroup>\n"
                + "    <TargetFramework>net11.0</TargetFramework>\n"
                + "    <Nullable>enable</Nullable>\n"
                + "    <ImplicitUsings>disable</ImplicitUsings>\n"
                + "  </PropertyGroup>\n"
                + "</Project>\n");
            File.WriteAllText(Path.Combine(Root, "Broken.cs"), source);
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }
    }
}
