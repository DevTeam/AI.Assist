using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Core;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// A session over a project that really is built, which is the only way to prove the two things a
/// fake cannot: that MSBuild answers with the sources and the references of a project, and that the
/// compilation built from that answer binds the declarations of the code.
/// </summary>
/// <remarks>
/// The project is created in a temporary directory instead of using a project of this repository: a
/// test must not depend on whether some other build has restored its subject, and a project of its own
/// is a project whose every declaration the test knows.
/// </remarks>
public class WorkspaceSessionIntegrationTests
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    /// <summary>One greeting.</summary>\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Owner { get; } = \"nobody\";\n"
        + "\n"
        + "        public string Text() => \"hi\";\n"
        + "    }\n"
        + "}\n";

    [Fact]
    public void ShouldCompileAProjectFromTheAnswerOfTheBuild()
    {
        using var project = new FreshProject("Fresh", Source);
        var services = new TestServices();
        var session = new WorkspaceSession(project.Root, services, new ProjectQuery(new MsBuild()));

        var result = session.Load("Fresh", CancellationToken.None);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Projects.Count.ShouldBe(1);

        var loaded = result.Projects[0];
        loaded.Loaded.ShouldBeTrue(loaded.Error);
        loaded.AssemblyName.ShouldBe("Fresh");
        loaded.TargetFramework.ShouldNotBeNullOrEmpty();

        // Two declarations of one class: the type and each of its two members. A count from the map
        // would describe another build, and the point of a loaded session is that it counts what it
        // actually bound.
        loaded.Declarations.ShouldBe(3);
        loaded.Compilation.ShouldNotBeNull();
        loaded.Compilation!.GetDiagnostics().Count(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .ShouldBe(0, string.Join(" | ", loaded.Compilation.GetDiagnostics().Take(5)));
    }

    [Fact]
    public void ShouldAnswerASecondLoadWithoutAskingTheBuild()
    {
        using var project = new FreshProject("Cached", Source);
        var query = new CountingQuery(new ProjectQuery(new MsBuild()));
        var session = new WorkspaceSession(project.Root, new TestServices(), query);

        var first = session.Load("Cached", CancellationToken.None);
        var second = session.Load("Cached", CancellationToken.None);

        first.Tier.ShouldBe(SessionTiers.Compilation, first.Reason);
        second.Tier.ShouldBe(SessionTiers.Compilation, second.Reason);

        // A loaded project is answered from memory: the second load must not pay for the build again.
        query.Calls.ShouldBe(1);
    }

    [Fact]
    public void ShouldFailWithAReasonWhenTheProjectCannotBeBuilt()
    {
        // A project file that names no SDK cannot be evaluated at all, which is the case a session has
        // to survive: the answer names the reason and the server keeps serving the other projects.
        using var directory = new TemporaryDirectory();
        File.WriteAllText(
            Path.Combine(directory.Root, "Broken.csproj"),
            "<Project><Target Name=\"Build\"><Message Text=\"nothing\" /></Target></Project>");

        var session = new WorkspaceSession(directory.Root, new TestServices(), new ProjectQuery(new MsBuild()));
        var result = session.Load("Broken", CancellationToken.None);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Projects.Count.ShouldBe(1);
        result.Projects[0].Loaded.ShouldBeFalse();
        result.Projects[0].Error.ShouldNotBeNullOrEmpty();
        result.Reason.ShouldNotBeNullOrEmpty();
    }

    /// <summary>Counts the questions a session asks the build, so a cache is visible.</summary>
    private sealed class CountingQuery : IProjectQuery
    {
        private readonly IProjectQuery _inner;

        public CountingQuery(IProjectQuery inner)
        {
            _inner = inner;
        }

        public int Calls { get; private set; }

        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken)
        {
            Calls++;
            return _inner.Query(projectPath, cancellationToken);
        }
    }

    /// <summary>A temporary directory that removes itself, so a failed test leaves nothing behind.</summary>
    private class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Root = Path.Combine(Path.GetTempPath(), "ai-assist-fresh-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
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
                // A build may still hold a file of the project on Windows; a leftover directory of a
                // test is not worth failing the run over.
            }
        }
    }

    /// <summary>One project of one source file, created where the platform keeps temporary files.</summary>
    private sealed class FreshProject : TemporaryDirectory
    {
        public FreshProject(string name, string source)
        {
            File.WriteAllText(
                Path.Combine(Root, name + ".csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
                + "  <PropertyGroup>\n"
                + "    <TargetFramework>net11.0</TargetFramework>\n"
                + "    <Nullable>enable</Nullable>\n"
                + "    <ImplicitUsings>disable</ImplicitUsings>\n"
                + "  </PropertyGroup>\n"
                + "</Project>\n");

            File.WriteAllText(Path.Combine(Root, "Hello.cs"), source);
        }
    }
}
