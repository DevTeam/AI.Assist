using AI.Assist.Abstractions;
using AI.Assist.Common;
using AI.Assist.Core;
using AI.Assist.Generator;
using AI.Assist.Tests.Integration;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Tests;

/// <summary>
/// The contract of the source generator with the build around it: what it does when the project
/// carries no map targets, what makes the fingerprint of its map change, and what it does when the
/// disk refuses a write. Every test drives the real generator over a real compilation, because what
/// a person sees is the map on the disk, not a private copy of the logic.
/// </summary>
public class GeneratorContractTests
{
    private readonly TestServices _services = new TestServices();
    private readonly GeneratorRunFactory _runs;

    public GeneratorContractTests()
    {
        _runs = new GeneratorRunFactory(_services);
    }

    private const string OrderFile = "src/Sample.Core/Order.cs";
    private const string LineFile = "src/Sample.Core/Line.cs";

    private const string OrderSource = """
        namespace Sample.Core;

        public sealed class Order
        {
            public string Name { get; set; } = string.Empty;
        }
        """;

    private const string LineSource = """
        namespace Sample.Core;

        public sealed class Line
        {
            public decimal Price { get; set; }
        }
        """;

    private GeneratorRun CreateRun(IEnumerable<string>? extraProperties = null, bool designTime = true) =>
        _runs.Create(
            new[] { (OrderFile, OrderSource), (LineFile, LineSource) },
            extraProperties: extraProperties,
            designTime: designTime);

    private static string ReadFingerprint(TestServices services, string workDirectory) =>
        services.IndexCache.ReadManifest(workDirectory)!.Fingerprint;

    [Fact]
    public void ShouldKeepTheMapWhenAProjectHasNoProjectPathProperty()
    {
        // A project without AI_AssistProjectPath is not a consumer: the generator must not write a map
        // out of a property a build of another kind happened to pass.
        using var run = _runs.Create(
            new[] { (OrderFile, OrderSource) },
            extraProperties: new[] { "AI_AssistProjectPath=" });

        run.Result.GeneratedSources.ShouldBeEmpty();
        Directory.Exists(run.WorkDirectory).ShouldBeFalse();
        run.Result.Diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenOnlyTheLangVersionChanges()
    {
        using var run = CreateRun(extraProperties: new[] { "LangVersion=10" });
        var before = ReadFingerprint(_services, run.WorkDirectory);

        using var other = CreateRun(extraProperties: new[] { "LangVersion=12" });
        var after = ReadFingerprint(_services, other.WorkDirectory);

        after.ShouldNotBe(before);
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenOnlyThePreprocessorSymbolsChange()
    {
        using var run = CreateRun();
        var before = ReadFingerprint(_services, run.WorkDirectory);

        // The symbols of a project are parsed into its syntax trees and not read from the analyzer
        // config: a build that only switches a DefineConstants must still invalidate the map.
        run.Update(editor => editor.WithPreprocessorSymbols("FEATURE"));
        var after = ReadFingerprint(_services, run.WorkDirectory);

        after.ShouldNotBe(before);
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenOnlyAConfigurationFileChanges()
    {
        using var run = CreateRun();
        var before = ReadFingerprint(_services, run.WorkDirectory);

        // The configuration files are the ones the generator discovers itself, not only the ones the
        // targets passed as a property: an .editorconfig that changes next to the project is an input.
        // An editor re-runs the generator after such a change, so the test forces a run over the same
        // text: the source hash is back to what it was and only the configuration differs.
        run.Repo.Write("src/.editorconfig", "root = true\n[*.cs]\nindent_style = space\n");
        run.Update(editor => editor.SetText(OrderFile, OrderSource));
        var after = ReadFingerprint(_services, run.WorkDirectory);

        after.ShouldNotBe(before);
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenOnlyAReferenceChanges()
    {
        using var run = CreateRun();
        var before = ReadFingerprint(_services, run.WorkDirectory);

        // Another reference assembly is another compilation of the same sources, so the map that was
        // written for the previous one is not trusted any more. The copy gets a path of its own: a
        // reference the compilation already holds is the same input and changes nothing.
        var extra = run.Repo.PathOf("libs/Extra.Core.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(extra)!);
        File.Copy(typeof(CodeMapGenerator).Assembly.Location, extra);
        run.Update(editor => editor.AddReference(MetadataReference.CreateFromFile(extra)));
        var after = ReadFingerprint(_services, run.WorkDirectory);

        after.ShouldNotBe(before);
    }

    [Fact]
    public void ShouldRewriteOnlyTheManifestWhenTheRulesChangeButTheDeclarationsDoNot()
    {
        using var run = CreateRun();
        var manifest = Path.Combine(run.WorkDirectory, IMapSchema.ProjectManifestFileName);
        var symbols = Path.Combine(run.WorkDirectory, IMapSchema.SymbolsFileName);
        var files = Path.Combine(run.WorkDirectory, IMapSchema.FilesFileName);
        var manifestWritten = File.GetLastWriteTimeUtc(manifest);
        var symbolsWritten = File.GetLastWriteTimeUtc(symbols);
        var filesWritten = File.GetLastWriteTimeUtc(files);

        // A change of the rules moves the fingerprint without adding or removing a declaration: the
        // manifest describes the new inputs, while the symbol and card files keep their bytes and their
        // modification time.
        Thread.Sleep(30);
        run.Repo.Write("src/.editorconfig", "root = true\n[*.cs]\nindent_style = space\n");
        run.Update(editor => editor.SetText(OrderFile, OrderSource));

        File.GetLastWriteTimeUtc(manifest).ShouldNotBe(manifestWritten);
        File.GetLastWriteTimeUtc(symbols).ShouldBe(symbolsWritten);
        File.GetLastWriteTimeUtc(files).ShouldBe(filesWritten);
    }

    [Fact]
    public void ShouldKeepCompilingWhenTheWorkDirectoryCannotBeWritten()
    {
        // A work directory that is a file cannot be written. The generator must still return its
        // source and report no diagnostic: the code is the product, the map is a convenience.
        using var run = CreateRun();
        var broken = Path.Combine(run.Repo.Root, "broken.txt");
        File.WriteAllText(broken, "not a directory");

        using var target = CreateRun(extraProperties: new[] { "AI_AssistWorkDirectory=" + broken + "/ai" });

        target.Result.Diagnostics.ShouldBeEmpty();
        target.Result.GeneratedSources.Length.ShouldBe(1);
        target.Result.GeneratedSources[0].SourceText.ToString().ShouldContain("AI.Assist");
    }

    [Fact]
    public void ShouldWriteTheSameBytesAsTheTaskOnTheSameInputs()
    {
        using var run = CreateRun(designTime: false);

        var fromGenerator = run.MapText(IMapSchema.ProjectManifestFileName);
        var writer = new MapWriter(new NdJson(), new MapPaths(), new DiFactsWriter(new NdJson(), new Hashing()));
        var expected = writer.Render(run.TaskMap(), run.Settings!.GeneratorVersion);

        fromGenerator.ShouldBe(expected.Contents[2]);
        run.MapText(IMapSchema.SymbolsFileName).ShouldBe(expected.Contents[0]);
        run.MapText(IMapSchema.FilesFileName).ShouldBe(expected.Contents[1]);
    }

    [Fact]
    public void ShouldUseTheSameFingerprintAsTheTask()
    {
        using var run = CreateRun(designTime: false);

        var fromGenerator = ReadFingerprint(_services, run.WorkDirectory);
        var fromTask = run.TaskMap().Fingerprint;

        fromGenerator.ShouldBe(fromTask);
    }
}
