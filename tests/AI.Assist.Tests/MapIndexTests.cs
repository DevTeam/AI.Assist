using System;
using System.IO;
using System.Linq;
using AI.Assist.Abstractions;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The level a session answers at when it holds no compilation: the maps a build wrote into
/// <c>obj/ai/</c> and the snapshot in <c>.ai/</c>. The tests write a map of their own instead of
/// depending on a build, so they describe exactly the declarations they assert on.
/// </summary>
public class MapIndexTests
{
    private readonly TestServices _services = new();

    [Fact]
    public void ShouldReadTheMapOfTheLastBuild()
    {
        using var repository = new MapRepository(_services);
        repository.WriteWorkDirectory(
            "Sample.Core",
            Entry("T:Sample.Core.Order", "Order", "class"),
            Entry("M:Sample.Core.Order.Add(Sample.Core.Line)", "Add", "method", "T:Sample.Core.Order"));

        var index = new MapIndex(repository.Root, _services);

        index.Symbols.Count.ShouldBe(2);
        index.Reason.ShouldBeEmpty();
        index.Sources.ShouldContain(source => source.EndsWith("Sample.Core", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ShouldFallBackToTheSnapshotWhenNoBuildLeftAMap()
    {
        using var repository = new MapRepository(_services);
        repository.WriteSnapshot("Sample.Core", Entry("T:Sample.Core.Order", "Order", "class"));

        var index = new MapIndex(repository.Root, _services);

        index.Symbols.Count.ShouldBe(1);
        index.Symbols[0].Id.ShouldBe("T:Sample.Core.Order");
        index.Sources.ShouldContain(source => source.StartsWith(IMapSchema.SnapshotDirectory + "/", StringComparison.Ordinal));
    }

    [Fact]
    public void ShouldSayWhyItHoldsNothing()
    {
        using var repository = new MapRepository(_services);

        var index = new MapIndex(repository.Root, _services);

        index.Symbols.Count.ShouldBe(0);

        // An empty answer is never silent: the reason names the two commands that would fill it.
        index.Reason.ShouldContain("obj/ai");
        index.Reason.ShouldContain(IMapSchema.SnapshotDirectory);
    }

    [Fact]
    public void ShouldKeepOneEntryPerDeclarationWhenAFrameworkRepeatsIt()
    {
        using var repository = new MapRepository(_services);
        repository.WriteWorkDirectory("Sample.Core", Entry("T:Sample.Core.Order", "Order", "class"));
        repository.WriteWorkDirectory("Sample.Core.netstandard2.0", Entry("T:Sample.Core.Order", "Order", "class"));

        var index = new MapIndex(repository.Root, _services);

        // Two frameworks of one project are two compilations of one declaration; a caller asks about a
        // declaration, so it is named once.
        index.Symbols.Count.ShouldBe(1);
    }

    [Fact]
    public void ShouldAnswerFromTheMapWhenAProjectIsNotLoaded()
    {
        using var repository = new MapRepository(_services);
        repository.WriteWorkDirectory(
            "Sample.Core",
            Entry("T:Sample.Core.Order", "Order", "class"),
            Entry("M:Sample.Core.Order.Add(Sample.Core.Line)", "Add", "method", "T:Sample.Core.Order"));

        var session = new WorkspaceSession(repository.Root, _services, new FailingQuery());
        var query = new SymbolQuery(_services, session, new MapIndex(repository.Root, _services));

        var found = query.Find("Add", 10);
        found.Tier.ShouldBe(SessionTiers.Map);
        found.Symbols.Length.ShouldBe(1);
        found.Symbols[0].Id.ShouldBe("M:Sample.Core.Order.Add(Sample.Core.Line)");
        found.Reason.ShouldContain("session_load");

        var card = query.Get("T:Sample.Core.Order");
        card.Symbol.ShouldNotBeNull();
        card.Symbol!.Kind.ShouldBe("class");

        // The map holds the reverse edges the build worked out, so the uses are known in terms of
        // declarations, and the answer says that it names declarations rather than places.
        var uses = query.References("M:Sample.Core.Order.Add(Sample.Core.Line)", 10);
        uses.Tier.ShouldBe(SessionTiers.Map);
        uses.Count.ShouldBe(1);
        uses.References[0].Id.ShouldBe("T:Sample.Core.Order");
        uses.Reason.ShouldContain("session_load");
    }

    [Fact]
    public void ShouldNotClaimThatADeclarationOutsideTheMapHasNoUses()
    {
        using var repository = new MapRepository(_services);
        repository.WriteWorkDirectory("Sample.Core", Entry("T:Sample.Core.Order", "Order", "class"));

        var session = new WorkspaceSession(repository.Root, _services, new FailingQuery());
        var query = new SymbolQuery(_services, session, new MapIndex(repository.Root, _services));

        var uses = query.References("T:Elsewhere.Thing", 10);

        uses.Tier.ShouldBe(SessionTiers.Map);
        uses.Count.ShouldBe(0);
        uses.Reason.ShouldContain("unknown");
    }

    private static SymbolEntry Entry(string id, string name, string kind, params string[] usedBy)
    {
        // A symbol entry is a plain class of the contract, so the reverse edges are assigned rather
        // than copied into a new instance.
        return new SymbolEntry
        {
            Id = id,
            Name = name,
            Namespace = "Sample.Core",
            Kind = kind,
            Signature = "public " + name,
            Accessibility = "public",
            File = "samples/Sample.Core/Order.cs",
            Span = "1:1-2:2",
            Project = "Sample.Core",
            UsedBy = usedBy
        };
    }

    /// <summary>The answer of a build that could not compile, so a session falls back to the map.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, System.Threading.CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }

    /// <summary>A repository whose map the test writes itself, in the layout a build produces.</summary>
    private sealed class MapRepository : IDisposable
    {
        private readonly TestServices _services;

        public MapRepository(TestServices services)
        {
            _services = services;
            Root = Path.Combine(Path.GetTempPath(), "ai-assist-map-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void WriteWorkDirectory(string project, params SymbolEntry[] entries)
        {
            var directory = _services.MapWriter.WorkDirectory(Root, project);
            Directory.CreateDirectory(directory);

            var result = new Core.IndexResult
            {
                Project = project,
                ProjectPath = project + ".csproj",
                Role = IMapRoles.Source,
                Fingerprint = "abc",
                Revision = "local"
            };

            foreach (var entry in entries)
            {
                result.Symbols.Add(entry);
            }

            _services.MapWriter.Write(directory, result, "1.0.0");
        }

        public void WriteSnapshot(string project, params SymbolEntry[] entries)
        {
            // A snapshot is the manifest plus one file per project, which is what `publish` writes and
            // what a session reads: nothing else of the snapshot is needed to answer a question.
            var snapshot = Path.Combine(Root, IMapSchema.SnapshotDirectory);
            var symbols = Path.Combine(snapshot, "symbols");
            Directory.CreateDirectory(symbols);

            int count;
            _services.NdJson.Write(Path.Combine(symbols, project + ".ndjson"), entries, (left, right) => string.CompareOrdinal(left.Id, right.Id), out count);

            var manifest = new SolutionManifest
            {
                SchemaVersion = IMapSchema.SchemaVersion,
                GeneratorVersion = "1.0.0",
                Revision = "local",
                Fingerprint = "abc",
                Projects =
                [
                    new ProjectManifest
                    {
                        Project = project,
                        ProjectPath = project + ".csproj",
                        Role = IMapRoles.Source,
                        Fingerprint = "abc",
                        Revision = "local",
                        Symbols = count
                    }
                ],
                SymbolFiles = ["symbols/" + project + ".ndjson"]
            };

            _services.NdJson.WriteText(
                Path.Combine(snapshot, IMapSchema.SolutionManifestFileName),
                _services.NdJson.Serialize(manifest) + "\n");
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A leftover directory of a test is harmless.
            }
        }
    }
}
