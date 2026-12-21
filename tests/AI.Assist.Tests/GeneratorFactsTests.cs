using AI.Assist.Abstractions;
using AI.Assist.Common;
using AI.Assist.Core;
using AI.Assist.Tests.Integration;

namespace AI.Assist.Tests;

/// <summary>
/// The facts of a container generator as the source generator sees them: a file the generator may
/// accept, refuse or find gone. The map copies the accepted facts into its work directory, so a
/// refused or removed file must not leave an old copy behind that the next run reads back as if the
/// container still reported it.
/// </summary>
public class GeneratorFactsTests
{
    private readonly TestServices _services = new TestServices();
    private readonly GeneratorRunFactory _runs;

    public GeneratorFactsTests()
    {
        _runs = new GeneratorRunFactory(_services);
    }

    private const string OrderFile = "src/Sample.Core/Order.cs";
    private const string FactsPath = "../../facts/di.ndjson";

    private const string OrderSource = """
        namespace Sample.Core;

        public sealed class Order
        {
            public decimal Total { get; set; }
        }
        """;

    private static string Facts(int schema = 1, string generator = "Pure.DI", string assembly = "Sample.Core")
    {
        var facts = new DiFacts { GeneratorVersion = "2.5.11", Assembly = assembly };
        facts.Setups.Add(new DiSetup { Composition = "Sample.Core.Composition" });
        var text = new DiFactsWriter(new NdJson(), new Hashing()).Render(facts);
        if (schema != 1)
        {
            text = text.Replace("\"schema\":1", "\"schema\":" + schema.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        if (!string.Equals(generator, IDiFactsSchema.Generator, StringComparison.Ordinal))
        {
            text = text.Replace("\"generator\":\"" + IDiFactsSchema.Generator + "\"", "\"generator\":\"" + generator + "\"", StringComparison.Ordinal);
        }

        return text;
    }

    private GeneratorRun CreateRun() =>
        _runs.Create(
            new[] { (OrderFile, OrderSource) },
            extraProperties: new[] { "AI_AssistFactsPath=" + FactsPath });

    /// <summary>
    /// Runs the generator again the way an editor does after a change on the disk: the compilation is
    /// a new one, so the incremental driver cannot answer from its cache of the previous pass.
    /// </summary>
    private static GeneratorRun Refresh(GeneratorRun run) =>
        run.Update(editor => editor.SetText(OrderFile, OrderSource));

    private IndexRequest Request(TempRepo repo)
    {
        repo.Write(OrderFile, OrderSource);
        var request = new IndexRequest(_services.Paths)
        {
            ProjectName = "Sample.Core",
            ProjectPath = "src/Sample.Core/Sample.Core.csproj",
            BaseDirectory = repo.Root
        };

        request.SourceFiles.Add(repo.PathOf(OrderFile));
        request.IntermediateDirectory = repo.PathOf("src/obj");
        return request;
    }

    [Fact]
    public void ShouldRemoveTheStaleCopyWhenAMapWithoutFactsIsWritten()
    {
        using var repo = new TempRepo();
        var result = _services.ProjectIndexer.Index(Request(repo), default);
        var workDirectory = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");

        result.DiFacts = new DiFactsAttachment(new DiFacts { Assembly = "Sample.Core" }, "abc", "{}", string.Empty);
        _services.MapWriter.Write(workDirectory, result, "1.0.0");
        File.Exists(Path.Combine(workDirectory, IDiFactsSchema.FileName)).ShouldBeTrue();

        // The next build of the same work directory has no facts: the copy of the previous one goes.
        result.DiFacts = DiFactsAttachment.None;
        var manifest = _services.MapWriter.Write(workDirectory, result, "1.0.0");

        manifest.Di.ShouldBeEmpty();
        manifest.DiEntries.ShouldBe(0);
        File.Exists(Path.Combine(workDirectory, IDiFactsSchema.FileName)).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRemoveTheStaleCopyOfTheFactsWhenTheFileIsRefused()
    {
        using var run = CreateRun();
        run.Repo.Write("facts/di.ndjson", Facts());
        Refresh(run);
        var accepted = _services.IndexCache.ReadManifest(run.WorkDirectory);
        accepted!.Di.ShouldNotBeEmpty();
        run.MapExists(IDiFactsSchema.FileName).ShouldBeTrue();

        // The container now reports a schema this map does not read. The map refuses it, and the copy
        // the previous run left in the work directory belongs to a statement that no longer holds.
        run.Repo.Write("facts/di.ndjson", Facts(schema: 2));
        Refresh(run);

        var manifest = _services.IndexCache.ReadManifest(run.WorkDirectory);
        manifest!.Di.ShouldBeEmpty();
        manifest.DiEntries.ShouldBe(0);
        run.MapExists(IDiFactsSchema.FileName).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRemoveTheStaleCopyOfTheFactsWhenTheFileIsRefusedForAnotherGenerator()
    {
        using var run = CreateRun();
        run.Repo.Write("facts/di.ndjson", Facts());
        Refresh(run);

        run.Repo.Write("facts/di.ndjson", Facts(generator: "Other.DI"));
        Refresh(run);

        _services.IndexCache.ReadManifest(run.WorkDirectory)!.Di.ShouldBeEmpty();
        run.MapExists(IDiFactsSchema.FileName).ShouldBeFalse();
    }

    [Fact]
    public void ShouldReportNoFactsWhenTheFileAtThePublishedPathIsGone()
    {
        using var run = CreateRun();
        run.Repo.Write("facts/di.ndjson", Facts());
        Refresh(run);
        _services.IndexCache.ReadManifest(run.WorkDirectory)!.Di.ShouldNotBeEmpty();

        // The container wrote its facts into the path the build published. The file is gone now, and
        // the copy in the work directory is the output of the map, not a statement of the container.
        File.Delete(run.Repo.PathOf("facts/di.ndjson"));
        Refresh(run);

        var manifest = _services.IndexCache.ReadManifest(run.WorkDirectory);
        manifest!.Di.ShouldBeEmpty();
        manifest.DiEntries.ShouldBe(0);
        run.MapExists(IDiFactsSchema.FileName).ShouldBeFalse();
    }
}
