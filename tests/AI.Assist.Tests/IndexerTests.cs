using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// Indexes real C# text with the Roslyn of the repository, so the tests cover the extraction path a
/// build uses: parse, bind, take the ids, edges and spans.
/// </summary>
public class IndexerTests
{
    private const string Source = """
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

            public decimal Total => Price;
        }

        /// <summary>An order and its lines.</summary>
        public class Order
        {
            private readonly List<Line> _lines = new();

            public void Add(Line line) => _lines.Add(line);

            /// <summary>Sum of the lines.</summary>
            public decimal Total
            {
                get
                {
                    var sum = 0m;
                    foreach (var line in _lines)
                    {
                        sum += line.Total;
                    }

                    return sum;
                }
            }
        }
        """;

    [Fact]
    public void ShouldExtractSignaturesSpansAndDocumentation()
    {
        using var repo = new TempRepo();
        var result = Index(repo, Source);

        var order = Find(result, "T:Sample.Core.Order");
        order.ShouldNotBeNull();
        order!.Kind.ShouldBe("class");
        order.Accessibility.ShouldBe("public");
        order.File.ShouldBe("src/Order.cs");
        order.Namespace.ShouldBe("Sample.Core");
        order.Documentation.ShouldBe("An order and its lines.");

        // The span is 1-based and points at the declaration, so a reader can jump to it.
        var startLine = int.Parse(order.Span.Split(':')[0], System.Globalization.CultureInfo.InvariantCulture);
        Source.Split('\n')[startLine - 1].ShouldContain("public class Order");

        var total = Find(result, "P:Sample.Core.Order.Total");
        total.ShouldNotBeNull();
        total!.Kind.ShouldBe("property");
        total.Documentation.ShouldBe("Sum of the lines.");
        total.Signature.ShouldContain("public decimal Total");
    }

    [Fact]
    public void ShouldNotIncludeBodies()
    {
        using var repo = new TempRepo();
        var result = Index(repo, Source);

        foreach (var symbol in result.Symbols)
        {
            symbol.Signature.ShouldNotContain("foreach");
            symbol.Signature.ShouldNotContain("sum +=");
            symbol.Signature.ShouldNotContain("Console.WriteLine");
        }
    }

    [Fact]
    public void ShouldRecordDependenciesAndReverseEdges()
    {
        using var repo = new TempRepo();
        var result = Index(repo, Source);

        var order = Find(result, "T:Sample.Core.Order");
        order!.Dependencies.ShouldContain("T:Sample.Core.Line");

        var line = Find(result, "T:Sample.Core.Line");
        line!.UsedBy.ShouldContain("T:Sample.Core.Order");

        Find(result, "M:Sample.Core.Order.Add(Sample.Core.Line)")!.Dependencies.ShouldContain("T:Sample.Core.Line");
    }

    [Fact]
    public void ShouldBeDeterministic()
    {
        using var repo = new TempRepo();
        var first = Index(repo, Source);
        var second = Index(repo, Source);

        first.Symbols.Select(symbol => symbol.Id).OrderBy(id => id, StringComparer.Ordinal)
            .ShouldBe(second.Symbols.Select(symbol => symbol.Id).OrderBy(id => id, StringComparer.Ordinal));
        first.Fingerprint.ShouldBe(second.Fingerprint);
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenASourceChanges()
    {
        using var repo = new TempRepo();
        var first = Index(repo, Source);
        var second = Index(repo, Source + "\n// a comment that a reader of the map does not need\n");

        second.Fingerprint.ShouldNotBe(first.Fingerprint);
    }

    [Fact]
    public void ShouldReportACompilerErrorAsADiagnostic()
    {
        using var repo = new TempRepo();
        var result = Index(repo, "namespace Sample.Core; public class Broken { public void Run() { Unknown(); } }");

        result.Diagnostics.ShouldContain(message => message.StartsWith("CS0103", StringComparison.Ordinal));
        Find(result, "T:Sample.Core.Broken").ShouldNotBeNull();
    }

    [Fact]
    public void ShouldWriteAndReadTheWorkDirectory()
    {
        using var repo = new TempRepo();
        var result = Index(repo, Source);
        var work = MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        new MapWriter().Write(work, result, "1.0.0");

        File.Exists(Path.Combine(work, MapSchema.SymbolsFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(work, MapSchema.FilesFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(work, MapSchema.ProjectManifestFileName)).ShouldBeTrue();

        var read = MapWriter.Read(work);
        read.Project.ShouldBe("Sample.Core");
        read.Symbols.Count.ShouldBe(result.Symbols.Count);
        read.Fingerprint.ShouldBe(result.Fingerprint);
    }

    [Fact]
    public void ShouldFillFileCards()
    {
        using var repo = new TempRepo();
        var result = Index(repo, Source);

        var card = result.Files.Single();
        card.Path.ShouldBe("src/Order.cs");
        card.Project.ShouldBe("Sample.Core");
        card.Role.ShouldBe("src");
        card.Lines.ShouldBeGreaterThan(10);
        card.PublicSymbols.ShouldBeGreaterThan(0);
        card.Sha256.Length.ShouldBe(64);
        card.Head.ShouldBe("namespace Sample.Core;");
    }

    [Fact]
    public void ShouldNotAcceptAnAbsolutePathInTheMap()
    {
        using var repo = new TempRepo();
        var result = Index(repo, Source);

        foreach (var symbol in result.Symbols)
        {
            MapPaths.IsRooted(symbol.File).ShouldBeFalse();
            symbol.File.ShouldNotContain(repo.Root.Replace('\\', '/'));
        }
    }

    internal static IndexResult Index(TempRepo repo, string source)
    {
        var file = repo.Write("src/Order.cs", source);
        var request = new IndexRequest
        {
            ProjectName = "Sample.Core",
            ProjectPath = "src/Sample.Core.csproj",
            BaseDirectory = repo.Root,
            LanguageVersion = "latest",
            OutputType = "Library",
            Role = "src"
        };

        request.SourceFiles.Add(file);
        foreach (var reference in Framework())
        {
            request.ReferencePaths.Add(reference);
        }

        return new ProjectIndexer(new FingerprintBuilder()).Index(request, default);
    }

    internal static SymbolEntry? Find(IndexResult result, string id)
    {
        foreach (var symbol in result.Symbols)
        {
            if (string.Equals(symbol.Id, id, StringComparison.Ordinal))
            {
                return symbol;
            }
        }

        return null;
    }

    /// <summary>The reference assemblies of the running framework, so a test needs no SDK probe.</summary>
    private static IEnumerable<string> Framework()
    {
        var directory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        var result = new List<string>();
        if (!string.IsNullOrEmpty(trusted))
        {
            foreach (var path in trusted!.Split(Path.PathSeparator))
            {
                if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    result.Add(path);
                }
            }
        }

        if (result.Count == 0)
        {
            result.AddRange(Directory.GetFiles(directory, "System*.dll"));
        }

        return result;
    }
}
