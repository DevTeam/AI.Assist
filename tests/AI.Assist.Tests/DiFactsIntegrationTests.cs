using System.Globalization;
using AI.Assist.Abstractions;
using AI.Assist.Common;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// The path a project's facts take through the map: found next to the project, copied into the work
/// directory, published into the snapshot and compared by <c>verify</c>. Every test drives the real
/// services over a temporary repository, so the file names and the layout are the ones a build uses.
/// The project name is the one <see cref="IndexingHarness"/> indexes, so the facts pass the assembly
/// check of the reader exactly as they do in a build.
/// </summary>
public class DiFactsIntegrationTests
{
    private const string Project = "Sample.Core";

    private const string Source = """
        namespace Sample.Core;

        public interface IFoo
        {
            void Run();
        }

        public sealed class Foo : IFoo
        {
            public void Run()
            {
            }
        }
        """;

    private readonly IndexingHarness _map = new IndexingHarness();

    /// <summary>
    /// A sidecar of one composition, written where a generator writes it: the facts directory of the
    /// intermediate output of the project.
    /// </summary>
    private static DiFacts Facts(string composition = "Sample.Core.Composition", string assembly = Project)
    {
        var facts = new DiFacts { GeneratorVersion = "2.5.11", Assembly = assembly };
        facts.Setups.Add(new DiSetup { Composition = composition });
        facts.Roots.Add(new DiRoot { Composition = composition, Name = "Root", Type = "Sample.Core.IFoo", IsPublic = true });
        facts.Bindings.Add(new DiBinding
        {
            Composition = composition,
            Id = 1,
            Contracts = new[] { "Sample.Core.IFoo" },
            Lifetime = "Singleton",
            Implementation = "Sample.Core.Foo",
            Source = "constructor"
        });

        return facts;
    }

    private void Sidecar(TempRepo repo, DiFacts? facts = null, int schema = 1, string relative = "src/obj/ai/" + Project + "/di.ndjson")
    {
        var text = new DiFactsWriter(new NdJson(), new Hashing()).Render(facts ?? Facts());
        if (schema != 1)
        {
            text = text.Replace("\"schema\":1", "\"schema\":" + schema.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        repo.Write(relative, text);
    }

    /// <summary>The map of one project, attached to facts the way a build attaches them.</summary>
    private IndexResult Index(TempRepo repo)
    {
        return _map.Index(repo, Source);
    }

    private IndexRequest Request(TempRepo repo)
    {
        var request = new IndexRequest(_map.Services.Paths)
        {
            ProjectName = Project,
            ProjectPath = "src/" + Project + ".csproj",
            BaseDirectory = repo.Root
        };

        request.IntermediateDirectory = repo.PathOf("src/obj");
        return request;
    }

    [Fact]
    public void ShouldFindTheFactsNextToTheProjectAndAcceptThem()
    {
        using var repo = new TempRepo();
        Sidecar(repo);

        var attachment = _map.Services.DiFacts.Read(Request(repo));

        attachment.HasFacts.ShouldBeTrue();
        attachment.Diagnostic.ShouldBeEmpty();
        attachment.Facts.Setups.Count.ShouldBe(1);
        attachment.Facts.Roots.Count.ShouldBe(1);
        attachment.Entries.ShouldBe(3);
        attachment.Fingerprint.Length.ShouldBe(64);
    }

    [Fact]
    public void ShouldFindTheSecondCandidateWhenTheWorkDirectoryHasNone()
    {
        using var repo = new TempRepo();
        Sidecar(repo, relative: "src/obj/ai/di.ndjson");

        var attachment = _map.Services.DiFacts.Read(Request(repo));

        attachment.HasFacts.ShouldBeTrue();
        attachment.Diagnostic.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldAttachTheFactsThroughTheIndexer()
    {
        using var repo = new TempRepo();
        Sidecar(repo);

        var result = Index(repo);

        result.Project.ShouldBe(Project);
        result.DiFacts.HasFacts.ShouldBeTrue();
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldHaveNoSectionAndNoErrorWhenTheFileIsAbsent()
    {
        using var repo = new TempRepo();
        var attachment = _map.Services.DiFacts.Read(Request(repo));

        attachment.HasFacts.ShouldBeFalse();
        attachment.Diagnostic.ShouldBeEmpty();
        attachment.Entries.ShouldBe(0);

        var map = _map.Services.Aggregator.Aggregate(new[] { Index(repo) }, "rev");
        var rendered = _map.Services.Renderer.Render(map, IMapSchema.MapBudget);
        rendered.Text.ShouldNotContain("Dependency injection");
    }

    [Fact]
    public void ShouldDiscardAnotherSchemaWithALowImportanceDiagnostic()
    {
        using var repo = new TempRepo();
        Sidecar(repo, schema: 2);

        var attachment = _map.Services.DiFacts.Read(Request(repo));

        attachment.HasFacts.ShouldBeFalse();
        attachment.Diagnostic.ShouldStartWith("DI facts:");
        attachment.Diagnostic.ShouldContain("schema 2");

        // The map is still built; the refusal is a note, not an error of the index.
        Index(repo).Symbols.Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void ShouldDiscardTheFactsOfAnotherAssembly()
    {
        using var repo = new TempRepo();
        Sidecar(repo, Facts(assembly: "Other.App"));

        var attachment = _map.Services.DiFacts.Read(Request(repo));

        attachment.HasFacts.ShouldBeFalse();
        attachment.Diagnostic.ShouldContain("Other.App");
        attachment.Diagnostic.ShouldContain(Project);
    }

    [Fact]
    public void ShouldCopyTheFactsIntoTheWorkDirectoryWhenAMapIsWritten()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var result = Index(repo);

        var workDirectory = _map.Services.MapWriter.WorkDirectory(repo.Root, Project);
        var manifest = _map.Services.MapWriter.Write(workDirectory, result, "1.0.0");

        File.Exists(Path.Combine(workDirectory, IDiFactsSchema.FileName)).ShouldBeTrue();
        manifest.Di.ShouldBe(result.DiFacts.Fingerprint);
        manifest.DiEntries.ShouldBe(3);

        var read = _map.Services.MapWriter.Read(workDirectory);
        read.Project.ShouldBe(Project);
    }

    [Fact]
    public void ShouldPublishTheFactsIntoTheSnapshot()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var result = Index(repo);

        var map = _map.Services.Aggregator.Aggregate(new[] { result }, "rev");
        var manifest = _map.Services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);

        manifest.DiFiles.ShouldBe(new[] { IDiFactsSchema.Directory + "/" + Project + ".ndjson" });
        File.Exists(repo.PathOf(".ai/di/" + Project + ".ndjson")).ShouldBeTrue();
        manifest.Projects[0].Di.ShouldBe(result.DiFacts.Fingerprint);
        manifest.Projects[0].DiEntries.ShouldBe(3);

        // The published copy is the file the generator wrote, byte for byte: a reader compares the
        // fingerprint inside it with the work directory and must not see a reformatted file.
        File.ReadAllBytes(repo.PathOf(".ai/di/" + Project + ".ndjson"))
            .ShouldBe(File.ReadAllBytes(repo.PathOf("src/obj/ai/" + Project + "/di.ndjson")));
    }

    [Fact]
    public void ShouldRenderTheCompositionsInTheMap()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var result = Index(repo);

        var map = _map.Services.Aggregator.Aggregate(new[] { result }, "rev");
        var rendered = _map.Services.Renderer.Render(map, IMapSchema.MapBudget);

        rendered.Text.ShouldContain("## Dependency injection");
        rendered.Text.ShouldContain("Compositions: 1");
        rendered.Text.ShouldContain("root `Root`");
        rendered.Text.ShouldContain("`.ai/di/<Project>.ndjson`");
    }

    [Fact]
    public void ShouldNoteTheMismatchOfTheFingerprintsInVerify()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var result = Index(repo);
        var map = _map.Services.Aggregator.Aggregate(new[] { result }, "rev");
        var manifest = _map.Services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);

        // The work directory the snapshot was published from agrees with it.
        _map.Services.Consistency.DiMismatch(manifest, new[] { result }).ShouldBeNull();

        // A build that reports other facts makes the snapshot describe a graph that no longer exists.
        var rebuilt = new IndexResult { Project = result.Project, ProjectPath = result.ProjectPath, Role = result.Role };
        rebuilt.DiFacts = new DiFactsAttachment(new DiFacts { Assembly = Project }, "0123456789abcdef", "{}", string.Empty);

        _map.Services.Consistency.DiMismatch(manifest, new[] { rebuilt }).ShouldBe(Project);
    }

    [Fact]
    public void ShouldRemoveAFactsFileOfAProjectTheSolutionNoLongerHas()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var result = Index(repo);
        var map = _map.Services.Aggregator.Aggregate(new[] { result }, "rev");
        _map.Services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);
        repo.Write(".ai/di/Old.ndjson", "{}\n");

        // A snapshot never claims a project the solution does not have: the stale copy goes away.
        _map.Services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);

        repo.Exists(".ai/di/Old.ndjson").ShouldBeFalse();
        repo.Exists(".ai/di/" + Project + ".ndjson").ShouldBeTrue();
    }

    /// <summary>
    /// A snapshot is published from work directories read back from the disk, not from the index of the
    /// build that wrote them. The facts live in a file of their own, so a read that ignores it makes
    /// <c>publish</c> drop the graph a build had reported while the map still looks complete.
    /// </summary>
    [Fact]
    public void ShouldCarryTheFactsThroughAReadOfWorkDirectory()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var result = Index(repo);
        var workDirectory = repo.PathOf("src/obj/ai/" + Project);
        _map.Services.MapWriter.Write(workDirectory, result, "1.0.0");

        // When
        var read = _map.Services.MapWriter.Read(workDirectory);

        // Then
        read.Project.ShouldBe(Project);
        read.DiFacts.HasFacts.ShouldBeTrue();
        read.DiFacts.Fingerprint.ShouldBe(result.DiFacts.Fingerprint);
        read.DiFacts.Entries.ShouldBe(result.DiFacts.Entries);
    }

    [Fact]
    public void ShouldPublishSymbolsWhenTheProjectHasNoFacts()
    {
        using var repo = new TempRepo();
        var result = Index(repo);

        var map = _map.Services.Aggregator.Aggregate(new[] { result }, "rev");
        var manifest = _map.Services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);

        // A project without a container keeps the snapshot it always had: no facts directory claim.
        manifest.DiFiles.ShouldBeEmpty();
        manifest.SymbolFiles.ShouldBe(new[] { "symbols/" + Project + ".ndjson" });
        manifest.Projects[0].Di.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldAcceptFactsOfAnAssemblyThatDiffersFromTheProjectName()
    {
        using var repo = new TempRepo();
        Sidecar(repo, Facts(assembly: "Company.Foo"));

        var request = Request(repo);
        request.AssemblyName = "Company.Foo";

        // A project sets AssemblyName and keeps its file name: the facts name the assembly, so the map
        // must accept them, or it silently loses the graph of a perfectly ordinary project.
        request.ProjectName.ShouldNotBe(request.AssemblyName);
        var attachment = _map.Services.DiFacts.Read(request);

        attachment.HasFacts.ShouldBeTrue();
        attachment.Diagnostic.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldStillRefuseFactsOfAnotherAssemblyWhenTheRequestNamesOne()
    {
        using var repo = new TempRepo();
        Sidecar(repo, Facts(assembly: "Other.App"));

        var request = Request(repo);
        request.AssemblyName = "Company.Foo";

        var attachment = _map.Services.DiFacts.Read(request);

        attachment.HasFacts.ShouldBeFalse();
        attachment.Diagnostic.ShouldContain("Other.App");
        attachment.Diagnostic.ShouldContain("Company.Foo");
    }

    [Fact]
    public void ShouldPreferThePathTheBuildPublished()
    {
        using var repo = new TempRepo();

        // The build moved the work directory: the documented guess points at an empty place, while the
        // published path is the one the container generator actually writes.
        Sidecar(repo, relative: "custom/facts/di.ndjson");

        var request = Request(repo);
        request.FactsPath = repo.PathOf("custom/facts/di.ndjson");

        var attachment = _map.Services.DiFacts.Read(request);

        attachment.HasFacts.ShouldBeTrue();
        attachment.Diagnostic.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReadFromThePathPassedToTheOverload()
    {
        using var repo = new TempRepo();
        Sidecar(repo, relative: "custom/facts/di.ndjson");

        // The request names no path of its own: the explicit argument is the only place the facts are,
        // and an overload that ignored it would silently return no facts.
        var request = Request(repo);
        request.FactsPath.ShouldBeEmpty();
        var attachment = _map.Services.DiFacts.Read(request, repo.PathOf("custom/facts/di.ndjson"));

        attachment.HasFacts.ShouldBeTrue();
        attachment.Diagnostic.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNotDuplicateThePublishedPathAmongTheCandidates()
    {
        using var repo = new TempRepo();
        Sidecar(repo);

        var request = Request(repo);
        request.FactsPath = repo.PathOf("src/obj/ai/" + Project + "/di.ndjson");

        var candidates = DiFactsPaths.Candidates(request, _map.Services.Paths);

        // The published path and the default obj/ai of the project remain, and the work directory that
        // repeats the published path is dropped instead of being read twice.
        candidates.Count.ShouldBe(2);
        candidates[0].ShouldBe(_map.Services.Paths.Canonicalize(request.FactsPath));
        candidates[1].ShouldBe(_map.Services.Paths.Canonicalize(repo.PathOf("src/obj/ai/di.ndjson")));
    }

    [Fact]
    public void ShouldNotReadTheCopyInTheWorkDirectoryWhenThePublishedPathIsSet()
    {
        using var repo = new TempRepo();

        // A previous build copied the facts into the work directory; the container now writes to the
        // path the build published, and that file is gone. The copy is output of the map, not a
        // statement of the container, so it must not be read back as if the container still had it.
        var workDirectory = repo.PathOf("src/obj/ai/" + Project);
        Sidecar(repo, relative: "src/obj/ai/" + Project + "/di.ndjson");

        var request = Request(repo);
        request.FactsPath = repo.PathOf("custom/facts/di.ndjson");

        var attachment = _map.Services.DiFacts.Read(request);

        File.Exists(Path.Combine(workDirectory, IDiFactsSchema.FileName)).ShouldBeTrue();
        attachment.HasFacts.ShouldBeFalse();
        attachment.Diagnostic.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenOnlyTheFactsChange()
    {
        using var repo = new TempRepo();
        Sidecar(repo);
        var before = _map.Services.FingerprintBuilder.Build(Request(repo));

        Sidecar(repo, Facts(composition: "Sample.Core.Other"));
        var after = _map.Services.FingerprintBuilder.Build(Request(repo));

        after.ShouldNotBe(before);
    }
}
