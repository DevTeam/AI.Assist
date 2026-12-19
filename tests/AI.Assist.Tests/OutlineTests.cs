using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The outline of one file: which declarations it holds, in which order and how deeply they nest. It is
/// the question a reader asks before opening a file, so what is proved here is that the answer describes
/// the file and not the compilation around it.
/// </summary>
public class OutlineTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public enum Color\n"
        + "    {\n"
        + "        Red,\n"
        + "        Green\n"
        + "    }\n"
        + "\n"
        + "    public sealed partial class Hello\n"
        + "    {\n"
        + "        private int _first, _second;\n"
        + "\n"
        + "        public string Text() => \"hi\";\n"
        + "\n"
        + "        public int Value { get; set; }\n"
        + "\n"
        + "        public sealed class Inner\n"
        + "        {\n"
        + "            public void Do() { }\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private const string Other =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed partial class Hello\n"
        + "    {\n"
        + "        public int More() => 1;\n"
        + "    }\n"
        + "}\n";

    private const string Documented =
        "namespace Fresh\n"
        + "{\n"
        + "    /// <summary>An order and its lines. It is a comment of two sentences.</summary>\n"
        + "    /// <remarks>A remark that a reader of the source would have to open the file for.</remarks>\n"
        + "    public sealed class Order\n"
        + "    {\n"
        + "        /// <summary>Sum of the lines.</summary>\n"
        + "        /// <returns>The total, in the currency of the order.</returns>\n"
        + "        public decimal Total() => 0;\n"
        + "    }\n"
        + "}\n";

    private readonly System.Collections.Generic.List<string> _roots = new();

    [Fact]
    public void ShouldListTheDeclarationsOfAFileInTheOrderTheyAreWritten()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Outline("Hello.cs", 50);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.File.ShouldBe("Hello.cs");
        result.Project.ShouldBe("Fresh");

        // A namespace is a container and not a declaration, the same way a position on it names none.
        result.Entries.Select(entry => entry.Name).ShouldBe(
            ["Color", "Red", "Green", "Hello", "_first", "_second", "Text", "Value", "Inner", "Do"]);
        result.Count.ShouldBe(10);
    }

    [Fact]
    public void ShouldReportHowDeepEachDeclarationNests()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Outline("Hello.cs", 50);

        result.Entries.Single(entry => entry.Name == "Color").Depth.ShouldBe(0);
        result.Entries.Single(entry => entry.Name == "Red").Depth.ShouldBe(1);
        result.Entries.Single(entry => entry.Name == "Text").Depth.ShouldBe(1);
        result.Entries.Single(entry => entry.Name == "Inner").Depth.ShouldBe(1);
        result.Entries.Single(entry => entry.Name == "Do").Depth.ShouldBe(2);
    }

    [Fact]
    public void ShouldNameTheTypeThatContainsADeclaration()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Outline("Hello.cs", 50);

        var text = result.Entries.Single(entry => entry.Name == "Text");
        text.Container.ShouldBe("T:Fresh.Hello");
        text.Id.ShouldBe("M:Fresh.Hello.Text~System.String");
        text.Span.ShouldMatch(@"^\d+:\d+-\d+:\d+$");

        // A member of a nested type names the nested type and not the outer one.
        result.Entries.Single(entry => entry.Name == "Do").Container.ShouldBe("T:Fresh.Hello.Inner");

        // A type at the top of a namespace is contained by no type of the file.
        result.Entries.Single(entry => entry.Name == "Hello").Container.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldListEachVariableOfAFieldSeparately()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Outline("Hello.cs", 50);

        // One line declares two members, and the map counts one declaration per variable: an outline
        // that named the line once would disagree with every other answer about the same file.
        result.Entries.Single(entry => entry.Name == "_first").Kind.ShouldBe("field");
        result.Entries.Single(entry => entry.Name == "_second").Kind.ShouldBe("field");
    }

    [Fact]
    public void ShouldDescribeTheFileItWasAskedAboutAndNotTheType()
    {
        var (_, symbols, _) = Loaded();

        var first = symbols.Outline("Hello.cs", 50);
        var second = symbols.Outline("Other.cs", 50);

        // One declaration of Hello is written in each file, so each outline names its own part only.
        first.Entries.Any(entry => entry.Name == "More").ShouldBeFalse();
        second.Entries.Select(entry => entry.Name).ShouldBe(["Hello", "More"]);
        second.Count.ShouldBe(2);
    }

    [Fact]
    public void ShouldPageAnOutlineByItsCursor()
    {
        var (_, symbols, _) = Loaded();

        var page = symbols.Outline("Hello.cs", 3);
        page.Entries.Length.ShouldBe(3);
        page.Truncated.ShouldBeTrue();
        page.NextCursor.ShouldNotBeNull();
        page.Count.ShouldBe(10);

        var next = symbols.Outline("Hello.cs", 3, page.NextCursor);
        next.Entries.Select(entry => entry.Name).ShouldBe(["Hello", "_first", "_second"]);
        next.Truncated.ShouldBeTrue();

        // The cursor names the last record received, so a continued answer neither repeats nor skips.
        next.Entries[0].Name.ShouldBe("Hello");
    }

    [Fact]
    public void ShouldSayThatAnOutlineNeedsALoadedProject()
    {
        var root = Directory(Source, Other);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));

        var result = symbols.Outline("Hello.cs", 50);

        // A map holds a span and not the nesting, so an outline from it would invent a shape.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
    }

    [Fact]
    public void ShouldSayWhenNoLoadedProjectCompilesTheFile()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Outline("Elsewhere.cs", 50);

        result.Entries.ShouldBeEmpty();
        result.Reason.ShouldContain("Elsewhere.cs");
    }

    [Fact]
    public void ShouldCarryTheFirstSentenceOfAComment()
    {
        var root = Directory(Documented, Other);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));

        var result = symbols.Outline("Hello.cs", 50);

        // One sentence and not the whole description: an outline is a list, and a member is one line of
        // it. The rest of the comment is one get_symbol call away.
        var order = result.Entries.Single(entry => entry.Name == "Order");
        order.Documentation.ShouldBe("An order and its lines.");

        var total = result.Entries.Single(entry => entry.Name == "Total");
        total.Documentation.ShouldBe("Sum of the lines.");
        total.Documentation.ShouldNotContain("Returns:");
    }

    [Fact]
    public void ShouldLeaveTheCommentOfAnUndocumentedDeclarationEmpty()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Outline("Hello.cs", 50);

        // An empty description is a gap in the source and not a defect of the answer: the field says so
        // instead of inventing a sentence.
        result.Entries.Single(entry => entry.Name == "Text").Documentation.ShouldBeEmpty();
    }

    private (IWorkspaceSession Session, ISymbolQuery Symbols, string Root) Loaded()
    {
        var root = Directory(Source, Other);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return (session, new SymbolQuery(services, session, new MapIndex(root, services)), root);
    }

    /// <summary>One project of two source files, removed when the test class is done with it.</summary>
    private string Directory(string source, string other)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-outline-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        _roots.Add(root);

        File.WriteAllText(
            Path.Combine(root, "Fresh.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(root, "Hello.cs"), source);
        File.WriteAllText(Path.Combine(root, "Other.cs"), other);
        return root;
    }

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            try
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }

    /// <summary>The answer of a build that could not compile, so a session falls back to the map.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }
}
