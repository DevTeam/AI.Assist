using System;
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

    private readonly IndexingHarness _map = new IndexingHarness();

    [Fact]
    public void ShouldExtractSignaturesSpansAndDocumentation()
    {
        using var repo = new TempRepo();
        var result = _map.Index(repo, Source);

        var order = _map.Find(result, "T:Sample.Core.Order");
        order.ShouldNotBeNull();
        order!.Kind.ShouldBe("class");
        order.Accessibility.ShouldBe("public");
        order.File.ShouldBe("src/Order.cs");
        order.Namespace.ShouldBe("Sample.Core");
        order.Documentation.ShouldBe("An order and its lines.");

        // The span is 1-based and points at the declaration, so a reader can jump to it.
        var startLine = int.Parse(order.Span.Split(':')[0], System.Globalization.CultureInfo.InvariantCulture);
        Source.Split('\n')[startLine - 1].ShouldContain("public class Order");

        var total = _map.Find(result, "P:Sample.Core.Order.Total");
        total.ShouldNotBeNull();
        total!.Kind.ShouldBe("property");
        total.Documentation.ShouldBe("Sum of the lines.");
        total.Signature.ShouldContain("public decimal Total");
    }

    [Fact]
    public void ShouldNotIncludeBodies()
    {
        using var repo = new TempRepo();
        var result = _map.Index(repo, Source);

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
        var result = _map.Index(repo, Source);

        var order = _map.Find(result, "T:Sample.Core.Order");
        order!.Dependencies.ShouldContain("T:Sample.Core.Line");

        var line = _map.Find(result, "T:Sample.Core.Line");
        line!.UsedBy.ShouldContain("T:Sample.Core.Order");

        _map.Find(result, "M:Sample.Core.Order.Add(Sample.Core.Line)")!.Dependencies.ShouldContain("T:Sample.Core.Line");
    }

    /// <summary>
    /// A generic type is referenced by its bare name in a base list, and the map knows it only by its
    /// documentation id, which ends with the arity. A project without project references filters by
    /// name, so an id that keeps the arity matches no identifier and the edge is lost.
    /// </summary>
    [Fact]
    public void ShouldRecordAnEdgeToAGenericInterfaceOfTheSameProject()
    {
        const string Generic = """
            namespace Sample.Core;

            public interface IValueEnumerator<T>
            {
                bool TryGetNext(out T value);
            }

            public struct FromArray<T> : IValueEnumerator<T>
            {
                public bool TryGetNext(out T value)
                {
                    value = default!;
                    return false;
                }
            }
            """;

        using var repo = new TempRepo();
        var result = _map.Index(repo, Generic);

        var implementation = _map.Find(result, "T:Sample.Core.FromArray`1");
        implementation.ShouldNotBeNull();
        implementation!.Dependencies.ShouldContain("T:Sample.Core.IValueEnumerator`1");

        var contract = _map.Find(result, "T:Sample.Core.IValueEnumerator`1");
        contract.ShouldNotBeNull();
        contract!.UsedBy.ShouldContain("T:Sample.Core.FromArray`1");
    }

    /// <summary>
    /// <c>new Service()</c> binds to a constructor, so the edge of the consumer points at
    /// <c>M:...Service.#ctor</c> and the type itself stays without a reverse edge. A reader who asks
    /// "who creates this type" therefore sees an empty <c>usedBy</c> on the type, and the one call site
    /// that matters is hidden behind a constructor id nobody searches for.
    /// </summary>
    [Fact]
    public void ShouldRecordTheTypeOfAConstructedObject()
    {
        const string Constructed = """
            namespace Sample.Core;

            public sealed class Service
            {
                public Service(int capacity)
                {
                }
            }

            public sealed class Consumer
            {
                public object Create() => new Service(3);
            }
            """;

        using var repo = new TempRepo();
        var result = _map.Index(repo, Constructed);

        var service = _map.Find(result, "T:Sample.Core.Service");
        service.ShouldNotBeNull();
        service!.UsedBy.ShouldContain(id => id.StartsWith("M:Sample.Core.Consumer.Create", StringComparison.Ordinal));
    }

    /// <summary>
    /// A partial type is declared once per file, and the documentation id is the same in every part, so
    /// the map held one row per file: a real solution had 206 rows more than declarations, and every
    /// count a reader made from the map was wrong. One row per declaration id, with every place it is
    /// declared, is what a reader counts.
    /// </summary>
    [Fact]
    public void ShouldNameAPartialTypeOnce()
    {
        const string PartOne = """
            namespace Sample.Core;

            public partial class Order
            {
                public decimal Total => 0m;
            }
            """;

        const string PartTwo = """
            namespace Sample.Core;

            /// <summary>An order and its lines.</summary>
            public partial class Order
            {
                public decimal Tax => Total * 0.2m;
            }
            """;

        using var repo = new TempRepo();
        var result = _map.Index(repo, "src", new[] { ("src/Order.cs", PartOne), ("src/Order.Tax.cs", PartTwo) });

        var rows = new List<SymbolEntry>();
        foreach (var symbol in result.Symbols)
        {
            if (string.Equals(symbol.Id, "T:Sample.Core.Order", StringComparison.Ordinal))
            {
                rows.Add(symbol);
            }
        }

        rows.Count.ShouldBe(1);
        var order = rows[0];
        order.Spans.Length.ShouldBe(2);
        order.Documentation.ShouldBe("An order and its lines.");

        // The parts see each other, so the edges of one part are the edges of the type.
        order.Dependencies.ShouldContain("P:Sample.Core.Order.Total");
    }

    [Fact]
    public void ShouldBeDeterministic()
    {
        using var repo = new TempRepo();
        var first = _map.Index(repo, Source);
        var second = _map.Index(repo, Source);

        _map.Ids(second).ShouldBe(_map.Ids(first));
        first.Fingerprint.ShouldBe(second.Fingerprint);
    }

    [Fact]
    public void ShouldChangeTheFingerprintWhenASourceChanges()
    {
        using var repo = new TempRepo();
        var first = _map.Index(repo, Source);
        var second = _map.Index(repo, Source + "\n// a comment that a reader of the map does not need\n");

        second.Fingerprint.ShouldNotBe(first.Fingerprint);
    }

    [Fact]
    public void ShouldReportACompilerErrorAsADiagnostic()
    {
        using var repo = new TempRepo();
        var result = _map.Index(repo, "namespace Sample.Core; public class Broken { public void Run() { Unknown(); } }");

        result.Diagnostics.ShouldContain(message => message.StartsWith("CS0103", StringComparison.Ordinal));
        _map.Find(result, "T:Sample.Core.Broken").ShouldNotBeNull();
    }

    [Fact]
    public void ShouldWriteAndReadTheWorkDirectory()
    {
        using var repo = new TempRepo();
        var result = _map.Index(repo, Source);
        var services = _map.Services;
        var work = services.MapWriter.WorkDirectory(repo.Root, "Sample.Core");
        services.MapWriter.Write(work, result, "1.0.0");

        File.Exists(Path.Combine(work, IMapSchema.SymbolsFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(work, IMapSchema.FilesFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(work, IMapSchema.ProjectManifestFileName)).ShouldBeTrue();

        var read = services.MapWriter.Read(work);
        read.Project.ShouldBe("Sample.Core");
        read.Symbols.Count.ShouldBe(result.Symbols.Count);
        read.Fingerprint.ShouldBe(result.Fingerprint);
    }

    [Fact]
    public void ShouldFillFileCards()
    {
        using var repo = new TempRepo();
        var result = _map.Index(repo, Source);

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
        var result = _map.Index(repo, Source);

        foreach (var symbol in result.Symbols)
        {
            _map.Services.Paths.IsRooted(symbol.File).ShouldBeFalse();
            symbol.File.ShouldNotContain(repo.Root.Replace('\\', '/'));
        }
    }

    /// <summary>
    /// A package can add a source file to a compilation, and such a file lives outside the repository.
    /// <c>Relative</c> keeps the full spelling of a path it cannot relate to the root, so the file and
    /// every declaration of it reached the snapshot as an absolute path: a name of the machine in a
    /// committed artifact, and a map that differs between two checkouts.
    /// </summary>
    [Fact]
    public void ShouldLeaveOutAFileOutsideTheRepository()
    {
        using var repo = new TempRepo();
        var outside = Path.Combine(Path.GetTempPath(), "ai-assist-outside", Guid.NewGuid().ToString("N") + ".cs");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, "namespace Sample.Core; public class FromPackage { }");

        try
        {
            var result = _map.Index(
                repo,
                "src",
                new[] { ("src/Order.cs", Source), (outside, "namespace Sample.Core; public class FromPackage { }") });

            _map.Find(result, "T:Sample.Core.FromPackage").ShouldBeNull();
            foreach (var symbol in result.Symbols)
            {
                _map.Services.Paths.IsRooted(symbol.File).ShouldBeFalse();
            }

            foreach (var card in result.Files)
            {
                _map.Services.Paths.IsRooted(card.Path).ShouldBeFalse();
            }

            result.Files.Count.ShouldBe(1);
        }
        finally
        {
            if (File.Exists(outside))
            {
                File.Delete(outside);
            }
        }
    }
}
