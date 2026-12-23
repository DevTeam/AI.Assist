using AI.Assist.Abstractions;
using AI.Assist.Cli;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// The snapshot is the map of the solution: MAP.md says only the projects of the solution are in it,
/// and a sample outside the solution is absent. A work directory another machine happened to build
/// (a sample with its own solution, a scratch project) used to enter the snapshot, so the same commit
/// produced different bytes on a developer machine and in a fresh clone. A work directory of another
/// schema version is a map of a format this reader does not know, and it was read as if it were current.
/// </summary>
public class SnapshotScopeTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldIgnoreAWorkDirectoryWrittenByAnotherSchemaVersion()
    {
        using var repo = new TempRepo();
        var directory = WriteMap(repo, "Demo.Core", "samples/DI.Demo/Demo.Core/Demo.Core.csproj", "T:Demo.Core.Order");
        var manifestPath = Path.Combine(directory, IMapSchema.ProjectManifestFileName);
        var manifest = _services.NdJson.Read<ProjectManifest>(manifestPath)[0];
        manifest.SchemaVersion = IMapSchema.SchemaVersion - 1;
        _services.NdJson.WriteText(manifestPath, _services.NdJson.Serialize(manifest) + "\n");

        _services.MapWriter.Read(directory).Project.ShouldBeEmpty();
        _services.MapWriter.EnumerateWorkDirectories(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNotReadAWorkDirectoryOfAnotherSchemaVersionEvenWhenTheSolutionListsTheProject()
    {
        using var repo = new TempRepo();
        repo.Write("AI.Assist.slnx", "<Solution>\n  <Project Path=\"src/App/App.csproj\" />\n</Solution>\n");
        var directory = WriteMap(repo, "App", "src/App/App.csproj", "T:App.Order");
        var manifestPath = Path.Combine(directory, IMapSchema.ProjectManifestFileName);
        var manifest = _services.NdJson.Read<ProjectManifest>(manifestPath)[0];
        manifest.SchemaVersion = IMapSchema.SchemaVersion - 1;
        _services.NdJson.WriteText(manifestPath, _services.NdJson.Serialize(manifest) + "\n");

        _services.MapWriter.Read(directory).Project.ShouldBeEmpty();
        _services.MapWriter.EnumerateWorkDirectories(repo.Root).ShouldBeEmpty();
    }

    [Fact]
    public void ShouldTakeOnlyTheProjectsOfTheRootSolution()
    {
        using var repo = new TempRepo();
        repo.Write("AI.Assist.slnx", "<Solution>\n  <Project Path=\"src/App/App.csproj\" />\n</Solution>\n");
        WriteMap(repo, "App", "src/App/App.csproj", "T:App.Order");
        WriteMap(repo, "Sample", "samples/Sample/Sample.csproj", "T:Sample.Order");

        var found = _services.MapWriter.EnumerateWorkDirectories(repo.Root);

        found.Count.ShouldBe(1);
        found[0].ShouldContain("App");
    }

    [Fact]
    public void ShouldTakeOnlyTheProjectsOfAClassicSlnFile()
    {
        using var repo = new TempRepo();
        repo.Write(
            "App.sln",
            "Microsoft Visual Studio Solution File, Format Version 12.00\n" +
            "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"src\", \"src\", \"{11111111-1111-1111-1111-111111111111}\"\n" +
            "EndProject\n" +
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"src\\App\\App.csproj\", \"{22222222-2222-2222-2222-222222222222}\"\n" +
            "EndProject\n");
        WriteMap(repo, "App", "src/App/App.csproj", "T:App.Order");
        WriteMap(repo, "Sample", "samples/Sample/Sample.csproj", "T:Sample.Order");

        var found = _services.MapWriter.EnumerateWorkDirectories(repo.Root);

        found.Count.ShouldBe(1);
        found[0].ShouldContain("App");
    }

    [Fact]
    public void ShouldTakeEveryWorkDirectoryWhenTheRootHasNoSolution()
    {
        using var repo = new TempRepo();
        repo.Write("samples/Sample.slnx", "<Solution>\n  <Project Path=\"Sample/Sample.csproj\" />\n</Solution>\n");
        WriteMap(repo, "App", "src/App/App.csproj", "T:App.Order");
        WriteMap(repo, "Sample", "samples/Sample/Sample.csproj", "T:Sample.Order");

        // A repository without a solution of its own is a folder the tool also works in: there is no
        // solution to define a scope, so every map under the root belongs to it.
        _services.MapWriter.EnumerateWorkDirectories(repo.Root).Count.ShouldBe(2);
    }

    [Fact]
    public void ShouldPublishOnlyTheProjectsOfTheSolutionAndVerifyThemFresh()
    {
        using var repo = new TempRepo();
        repo.Write("AI.Assist.slnx", "<Solution>\n  <Project Path=\"src/App/App.csproj\" />\n</Solution>\n");
        WriteMap(repo, "App", "src/App/App.csproj", "T:App.Order");
        WriteMap(repo, "Sample", "samples/Sample/Sample.csproj", "T:Sample.Order");
        var console = new RecordingConsole();
        var locator = new RepositoryLocator(_services);
        var commands = new Commands(_services, locator, console);

        commands.Publish(repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0, console.Error);

        console.Out.ShouldContain("Published 1 projects");
        var manifest = _services.SnapshotWriter.Read(repo.Root);
        manifest.ShouldNotBeNull();
        manifest!.Projects.ShouldHaveSingleItem().Project.ShouldBe("App");
        repo.Read(".ai/MAP.md").ShouldNotContain("Sample.Order");
        repo.Exists(".ai/symbols/Sample.ndjson").ShouldBeFalse();

        console.Clear();
        commands.Verify(repo.Root).ShouldBe(0, console.Error);
    }

    /// <summary>Writes the work directory of one project the way a build leaves it.</summary>
    private string WriteMap(TempRepo repo, string project, string projectPath, string id)
    {
        var directory = _services.MapWriter.WorkDirectory(repo.Root, project);
        var result = new IndexResult
        {
            Project = project,
            ProjectPath = projectPath,
            Role = IMapRoles.Source,
            Fingerprint = project + "-fingerprint",
            Revision = "nogit"
        };
        result.Symbols.Add(new SymbolEntry
        {
            Id = id,
            Name = id.Substring(id.LastIndexOf(".", StringComparison.Ordinal) + 1),
            Namespace = "App",
            Kind = "class",
            Signature = "public class Order",
            Accessibility = "public",
            File = "src/Order.cs",
            Span = "1:1-2:2",
            Project = project
        });
        Directory.CreateDirectory(directory);
        _services.MapWriter.Write(directory, result, "1.0.0");
        return directory;
    }

    private sealed class RecordingConsole : IConsole
    {
        private readonly System.Text.StringBuilder _out = new();
        private readonly System.Text.StringBuilder _error = new();

        public string Out => _out.ToString();

        public string Error => _error.ToString();

        public void WriteLine(string text) => _out.AppendLine(text);

        public void WriteError(string text) => _error.AppendLine(text);

        public void Clear()
        {
            _out.Clear();
            _error.Clear();
        }
    }
}
