using AI.Assist.Abstractions;
using AI.Assist.Common;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Tests.Integration;

/// <summary>
/// Checks the source generator as a whole: it runs on a real compilation, writes the real map to
/// <c>obj/ai/</c>, follows an edit and agrees with the MSBuild task byte for byte. The tests do not
/// read the internals of the generator; they look at what a person or an agent would see.
/// </summary>
public class GeneratorIntegrationTests
{
    private readonly TestServices _services = new TestServices();
    private readonly GeneratorRunFactory _runs;

    public GeneratorIntegrationTests()
    {
        _runs = new GeneratorRunFactory(_services);
    }

    private const string ProgramFile = "src/Sample.Core/Program.cs";
    private const string OrderFile = "src/Sample.Core/Order.cs";
    private const string LineFile = "src/Sample.Core/Line.cs";

    private const string ProgramSource = """
        namespace Sample.Core;

        public static class Program
        {
            public static void Main()
            {
                var order = new Order();
                order.Add(new Line("first", 1m));
            }
        }
        """;

    private const string OrderSource = """
        using System.Collections.Generic;

        namespace Sample.Core;

        /// <summary>An order and its lines.</summary>
        public class Order
        {
            private readonly List<Line> _lines = new();

            public void Add(Line line) => _lines.Add(line);

            /// <summary>Sum of the lines.</summary>
            public decimal Total => _lines.Sum(line => line.Price);
        }
        """;

    private const string LineSource = """
        namespace Sample.Core;

        /// <summary>One line of an order.</summary>
        public sealed class Line
        {
            public Line(string name, decimal price)
            {
                Name = name;
                Price = price;
            }

            public string Name { get; }

            public decimal Price { get; }
        }
        """;

    [Fact]
    public void ShouldWriteTheMapWhileTheCompilationRuns()
    {
        using var run = CreateRun();

        // Nothing was on the disk before the driver ran: the generator wrote the map itself.
        run.MapExists(IMapSchema.ProjectManifestFileName).ShouldBeTrue();
        run.MapExists(IMapSchema.SymbolsFileName).ShouldBeTrue();
        run.MapExists(IMapSchema.FilesFileName).ShouldBeTrue();

        var manifest = _services.IndexCache.ReadManifest(run.WorkDirectory);
        manifest.ShouldNotBeNull();
        manifest.SchemaVersion.ShouldBe(IMapSchema.SchemaVersion);
        manifest.Project.ShouldBe("Sample.Core");
        manifest.ProjectPath.ShouldBe("src/Sample.Core/Sample.Core.csproj");
        manifest.Role.ShouldBe("src");
        manifest.GeneratorVersion.ShouldBe("1.0.0");
        manifest.Revision.ShouldBe("local");
        manifest.Files.ShouldBe(3);
    }

    [Fact]
    public void ShouldDescribeTheSameCodeAsTheMsbuildTask()
    {
        using var run = CreateRun();

        var fromGenerator = _services.MapWriter.Read(run.WorkDirectory);
        var fromTask = run.TaskMap();

        // The two paths share the extraction, and this test is what proves it: a map written while a
        // person edits an IDE is the map a build would have written over the same files. The map on
        // disk is sorted by documentation id, while an in-memory result keeps the declaration order,
        // so both sides are compared in the documented order.
        var ordered = fromTask.Symbols.OrderBy(symbol => symbol.Id, StringComparer.Ordinal).ToList();
        fromGenerator.Fingerprint.ShouldBe(fromTask.Fingerprint);
        fromGenerator.Symbols.Select(symbol => symbol.Id).ShouldBe(ordered.Select(symbol => symbol.Id));
        fromGenerator.Symbols.Select(symbol => symbol.Signature).ShouldBe(ordered.Select(symbol => symbol.Signature));
        fromGenerator.Symbols.Select(symbol => symbol.Span).ShouldBe(ordered.Select(symbol => symbol.Span));
        fromGenerator.Files.Select(card => card.Sha256)
            .ShouldBe(fromTask.Files.OrderBy(card => card.Path, StringComparer.Ordinal).Select(card => card.Sha256));
    }

    [Fact]
    public void ShouldWriteTheSameBytesAsTheTaskWould()
    {
        using var run = CreateRun();

        // The manifest of the generator and the one the task would write have to agree in every field
        // a reader sees: nobody must be able to tell which one wrote it.
        var fromGenerator = File.ReadAllText(Path.Combine(run.WorkDirectory, IMapSchema.ProjectManifestFileName));
        var task = run.TaskMap();
        var writer = new MapWriter(new NdJson(), new MapPaths(), new DiFactsWriter(new NdJson(), new Hashing()));
        var expected = writer.Render(task, run.Settings!.GeneratorVersion);
        var manifestIndex = Array.IndexOf(writer.FileNames.ToArray(), IMapSchema.ProjectManifestFileName);

        // The task map is built from the same files, so even the fingerprint of the two is the same.
        fromGenerator.ShouldBe(expected.Contents[manifestIndex]);
    }

    [Fact]
    public void ShouldFollowAnEditOfAComment()
    {
        using var run = CreateRun();
        run.MapText(IMapSchema.SymbolsFileName).ShouldNotContain("A customer of the shop.");

        // A comment is written before the code it explains: the map of an unsaved buffer has to carry
        // it, or a person documenting a member sees no change until a build.
        run.Update(editor => editor.Replace(
            LineFile,
            "/// <summary>One line of an order.</summary>",
            "/// <summary>A customer of the shop.</summary>\n/// <remarks>Named by the <see cref=\"Order\"/> it places.</remarks>"));

        var symbols = run.MapText(IMapSchema.SymbolsFileName);
        symbols.ShouldContain("A customer of the shop. Remarks: Named by the Order it places.");

        var line = _services.MapWriter.Read(run.WorkDirectory).Symbols.Single(symbol => symbol.Id == "T:Sample.Core.Line");
        line.Dependencies.ShouldContain("T:Sample.Core.Order");
    }

    [Fact]
    public void ShouldFollowAnEditOfADeclaration()
    {
        using var run = CreateRun();
        var before = run.MapText(IMapSchema.SymbolsFileName);
        before.ShouldContain("Sample.Core.Line");

        run.Update(editor => editor.Replace(LineFile, "public sealed class Line", "public sealed class InvoiceLine"));

        var after = run.MapText(IMapSchema.SymbolsFileName);
        after.ShouldContain("Sample.Core.InvoiceLine");
        after.ShouldNotContain("Sample.Core.Line");
        after.ShouldNotBe(before);
    }

    [Fact]
    public void ShouldAddACardOfANewFile()
    {
        using var run = CreateRun();
        run.MapText(IMapSchema.FilesFileName).ShouldNotContain("Customer.cs");

        run.Update(editor => editor.AddFile(
            "src/Sample.Core/Customer.cs",
            "namespace Sample.Core;\n\npublic sealed class Customer\n{\n    public string Name { get; set; } = string.Empty;\n}\n"));

        run.MapText(IMapSchema.FilesFileName).ShouldContain("Customer.cs");
        run.MapText(IMapSchema.SymbolsFileName).ShouldContain("T:Sample.Core.Customer");
    }

    [Fact]
    public void ShouldForgetTheCardOfADeletedFile()
    {
        using var run = CreateRun();
        run.MapText(IMapSchema.FilesFileName).ShouldContain("Line.cs");

        run.Update(editor => editor.RemoveFile(LineFile));

        // A stale card is worse than no map: an agent would read a file that no longer exists.
        run.MapText(IMapSchema.FilesFileName).ShouldNotContain("Line.cs");
        run.MapText(IMapSchema.SymbolsFileName).ShouldNotContain("T:Sample.Core.Line");
    }

    [Fact]
    public void ShouldNotWriteWhenNothingChanged()
    {
        using var run = CreateRun();
        var manifestPath = Path.Combine(run.WorkDirectory, IMapSchema.ProjectManifestFileName);
        var written = File.GetLastWriteTimeUtc(manifestPath);

        Thread.Sleep(20);
        run.Rerun();

        File.GetLastWriteTimeUtc(manifestPath).ShouldBe(written);
    }

    [Fact]
    public void ShouldNotReportTheErrorsOfCodeBeingTyped()
    {
        using var run = CreateRun();

        // A half-written method is what an editor compiles all day; reporting it would flood the error
        // list with defects of a code that is not finished yet.
        run.Update(editor => editor.Replace(OrderFile, "public decimal Total => _lines.Sum(line => line.Price);", "public decimal Total => _lines.Sum(line =>"));

        var manifest = _services.IndexCache.ReadManifest(run.WorkDirectory);
        manifest.ShouldNotBeNull();
        run.Result.Diagnostics.ShouldBeEmpty();

        // The rest of the project is still described: the map is partial, not absent.
        run.MapText(IMapSchema.SymbolsFileName).ShouldContain("T:Sample.Core.Line");
    }

    [Fact]
    public void ShouldDoNothingInAProjectWithoutTheTargets()
    {
        using var run = _runs.CreateWithoutTargets(new[] { (OrderFile, OrderSource), (LineFile, LineSource) });

        // The generator lives in an assembly that also runs the task; a project that never asked for a
        // map must compile exactly as before, and a map must not appear out of nowhere.
        run.Result.GeneratedSources.ShouldBeEmpty();
        Directory.Exists(run.WorkDirectory).ShouldBeFalse();
    }

    [Fact]
    public void ShouldDescribeATestProjectCompactly()
    {
        using var run = _runs.Create(
            new[] { (OrderFile, OrderSource), (LineFile, LineSource) },
            projectName: "Sample.Tests",
            role: IMapRoles.Test,
            projectPath: "tests/Sample.Tests/Sample.Tests.csproj");

        var manifest = _services.IndexCache.ReadManifest(run.WorkDirectory);
        manifest!.Role.ShouldBe(IMapRoles.Test);

        // A test project gets no reverse edges: nobody reads them, and they double the size of the map.
        foreach (var symbol in _services.MapWriter.Read(run.WorkDirectory).Symbols)
        {
            symbol.UsedBy.ShouldBeEmpty();
        }
    }

    [Fact]
    public void ShouldKeepTheMapInsideTheWorkDirectory()
    {
        using var run = CreateRun();

        // The map is build output. A write outside obj/ai would end up in a commit.
        var files = Directory.GetFiles(run.WorkDirectory);
        files.Length.ShouldBe(3);
        foreach (var file in files)
        {
            _services.Paths.IsWithin(run.WorkDirectory, file).ShouldBeTrue();
        }
    }

    [Fact]
    public void ShouldDescribeTheDocumentationWhenTheCompilerParsesWithoutDocumentation()
    {
        // A build with GenerateDocumentationFile unset gives the compiler syntax trees in
        // DocumentationMode.None, so every GetDocumentationCommentXml of that compilation is empty.
        // The task indexes the same files with documentation parsed, and the two maps may not differ.
        using var run = _runs.Create(
            new[] { (ProgramFile, ProgramSource), (OrderFile, OrderSource), (LineFile, LineSource) },
            documentationMode: DocumentationMode.None);

        var symbols = run.MapText(IMapSchema.SymbolsFileName);
        symbols.ShouldContain("Sum of the lines.");
        symbols.ShouldContain("One line of an order.");
        symbols.ShouldContain("An order and its lines.");

        var cards = run.MapText(IMapSchema.FilesFileName);
        cards.ShouldContain("\"summary\":\"One line of an order.\"");
        cards.ShouldContain("\"summary\":\"An order and its lines.\"");

        var fromTask = run.TaskMap();
        fromTask.Symbols.Single(symbol => symbol.Id == "T:Sample.Core.Line").Documentation.ShouldBe("One line of an order.");
    }

    [Fact]
    public void ShouldWriteTheSameBytesAsTheTaskWhenTheCompilerParsesWithoutDocumentation()
    {
        using var run = _runs.Create(
            new[] { (ProgramFile, ProgramSource), (OrderFile, OrderSource), (LineFile, LineSource) },
            documentationMode: DocumentationMode.None);

        var ordered = run.TaskMap().Symbols.OrderBy(symbol => symbol.Id, StringComparer.Ordinal).ToList();
        var fromGenerator = _services.MapWriter.Read(run.WorkDirectory);
        fromGenerator.Symbols.Select(symbol => symbol.Id).ShouldBe(ordered.Select(symbol => symbol.Id));
        fromGenerator.Symbols.Select(symbol => symbol.Documentation).ShouldBe(ordered.Select(symbol => symbol.Documentation));
        fromGenerator.Files.Select(card => card.Summary)
            .ShouldBe(run.TaskMap().Files.OrderBy(card => card.Path, StringComparer.Ordinal).Select(card => card.Summary));
    }

    [Fact]
    public void ShouldWriteTheSameBytesAsTheTaskWhenTheCompilerDoesNotGenerateDocumentationFile()
    {
        using var run = CreateRun();

        // A build with GenerateDocumentationFile unset gives the compiler syntax trees in
        // DocumentationMode.None, so every GetDocumentationCommentXml of that compilation is empty.
        // The task indexes the same files with documentation parsed, and the two maps may not differ.
        using var plain = _runs.Create(
            new[] { (ProgramFile, ProgramSource), (OrderFile, OrderSource), (LineFile, LineSource) },
            documentationMode: DocumentationMode.None);

        plain.MapText(IMapSchema.SymbolsFileName).ShouldBe(run.MapText(IMapSchema.SymbolsFileName));
        plain.MapText(IMapSchema.FilesFileName).ShouldBe(run.MapText(IMapSchema.FilesFileName));
    }

    private GeneratorRun CreateRun() =>
        _runs.Create(new[]
        {
            (ProgramFile, ProgramSource),
            (OrderFile, OrderSource),
            (LineFile, LineSource)
        });
}
