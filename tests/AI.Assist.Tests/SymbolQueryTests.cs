using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The queries over declarations, driven over a project that really is compiled. The point of these
/// tests is the contract: an answer of a session names a declaration by the documentation id the map
/// uses, spells its signature the same way and points at the same span, and it never claims a
/// declaration has no uses when it merely does not know them.
/// </summary>
public class SymbolQueryTests : IDisposable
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
        + "\n"
        + "    public static class Uses\n"
        + "    {\n"
        + "        public static string Twice()\n"
        + "        {\n"
        + "            var hello = new Hello();\n"
        + "            return hello.Text() + hello.Text();\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    [Fact]
    public void ShouldFindADeclarationByName()
    {
        var (session, symbols) = Loaded();

        var result = symbols.Find("Text", 50);

        result.Tier.ShouldBe(SessionTiers.Compilation);
        result.Reason.ShouldBeEmpty();
        result.Symbols.ShouldNotBeEmpty();

        var text = result.Symbols.Single(symbol => symbol.Id.StartsWith("M:Fresh.Hello.Text", StringComparison.Ordinal));
        text.Kind.ShouldBe("method");
        text.Signature.ShouldBe("public string Text()");
        text.File.ShouldBe("Hello.cs");
        text.Span.ShouldNotBeNullOrEmpty();

        // A span is 1-based on both ends and names a place a reader can open.
        text.Span.ShouldMatch(@"^\d+:\d+-\d+:\d+$");
    }

    [Fact]
    public void ShouldDescribeADeclarationByItsId()
    {
        var (session, symbols) = Loaded();
        var id = "T:Fresh.Hello";

        var info = symbols.Get(id).Symbol;

        info.ShouldNotBeNull();
        info!.Id.ShouldBe(id);
        info.Name.ShouldBe("Hello");
        info.Namespace.ShouldBe("Fresh");
        info.Kind.ShouldBe("class");
        info.Accessibility.ShouldBe("public");

        // The comment of a declaration becomes one description, exactly as a line of the map carries it.
        info.Documentation.ShouldBe("One greeting.");
        info.Project.ShouldBe("Fresh");
    }

    [Fact]
    public void ShouldFindTheUsesOfADeclaration()
    {
        var (session, symbols) = Loaded();
        var id = "M:Fresh.Hello.Text";

        var result = symbols.References(id, 50);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Id.ShouldBe(id);
        result.Count.ShouldBe(2);
        result.Truncated.ShouldBeFalse();
        result.References.Length.ShouldBe(2);
        result.References.ShouldAllBe(reference => reference.File == "Hello.cs");
        result.References.ShouldAllBe(reference => reference.Text.Contains("hello.Text()", StringComparison.Ordinal));

        // Both uses sit in the declaration that calls them, which is what a reader needs to open next.
        result.References.ShouldAllBe(reference => reference.Id.StartsWith("M:Fresh.Uses.Twice", StringComparison.Ordinal));
    }

    [Fact]
    public void ShouldNotCountTheDeclarationAsAUseOfItself()
    {
        var (session, symbols) = Loaded();

        var result = symbols.References("T:Fresh.Hello", 50);

        // The constructor call is a use of the type; its own declaration is not.
        result.References.ShouldAllBe(reference => !reference.Text.Contains("public sealed class Hello", StringComparison.Ordinal));
    }

    [Fact]
    public void ShouldSayThatUsesAreUnknownForADeclarationItDoesNotHold()
    {
        var (session, symbols) = Loaded();

        var result = symbols.References("M:System.String.Format(System.String)", 50);

        // "No uses" and "I do not know the uses" are different answers, and a session must never
        // give the first when it means the second.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("unknown");
        result.Count.ShouldBe(0);
    }

    [Fact]
    public void ShouldAnswerNoSearchBeforeAProjectIsLoaded()
    {
        var directory = new FreshDirectory("Fresh", Source);
        try
        {
            var services = new TestServices();
            var session = new WorkspaceSession(directory.Root, services, new ProjectQuery(new MsBuild()));
            var symbols = new SymbolQuery(services, session, new MapIndex(directory.Root, services));

            var result = symbols.Find("Hello", 50);

            // A search never loads a project on its own: it says what to do instead, and the tier says
            // that the answer came from no compilation at all.
            result.Tier.ShouldBe(SessionTiers.Map);
            result.Symbols.ShouldBeEmpty();
            result.Reason.ShouldContain("session_load");
        }
        finally
        {
            directory.Dispose();
        }
    }

    [Fact]
    public void ShouldCutALongAnswerAndSaySo()
    {
        var (session, symbols) = Loaded();

        var result = symbols.Find("e", 2);

        result.Truncated.ShouldBeTrue();
        result.Symbols.Length.ShouldBe(2);
        result.NextCursor.ShouldNotBeNull();
    }

    [Fact]
    public void ShouldContinueASearchAfterTheLastRecordItReturned()
    {
        var (session, symbols) = Loaded();

        var first = symbols.Find("e", 2);
        var second = symbols.Find("e", 2, first.NextCursor);

        // A continuation starts after the last record the caller received, so no record is repeated
        // and none is skipped, which a page number would not guarantee once the code changes.
        second.Symbols.ShouldNotBeEmpty();
        first.Symbols.Select(symbol => symbol.Id)
            .Intersect(second.Symbols.Select(symbol => symbol.Id))
            .ShouldBeEmpty();

        // Together the two pages are the head of one ordered list.
        var all = symbols.Find("e", 400);
        all.Symbols.Take(first.Symbols.Length + second.Symbols.Length).Select(symbol => symbol.Id)
            .ShouldBe(first.Symbols.Concat(second.Symbols).Select(symbol => symbol.Id));
    }

    [Fact]
    public void ShouldWalkTheWholeListWithoutLosingARecord()
    {
        var (session, symbols) = Loaded();
        var all = symbols.Find("e", 400).Symbols.Select(symbol => symbol.Id).ToList();

        var walked = new List<string>();
        string? cursor = null;
        do
        {
            var page = symbols.Find("e", 2, cursor);
            walked.AddRange(page.Symbols.Select(symbol => symbol.Id));
            cursor = page.NextCursor;
        }
        while (cursor != null);

        // The last page has no cursor, and the walk covers the list exactly once.
        walked.ShouldBe(all);
        walked.Count.ShouldBe(walked.Distinct().Count());
    }

    [Fact]
    public void ShouldStartOverWhenTheCursorNamesNoRecord()
    {
        var (session, symbols) = Loaded();

        var first = symbols.Find("e", 2);
        var stale = symbols.Find("e", 2, "no such record");

        // A cursor of a code that has changed since is not an error: the answer starts again and
        // carries a fresh cursor, which is more useful than a failure a caller cannot act on.
        stale.Symbols.Select(symbol => symbol.Id).ShouldBe(first.Symbols.Select(symbol => symbol.Id));
        stale.NextCursor.ShouldBe(first.NextCursor);
    }

    [Fact]
    public void ShouldPageTheUsesOfADeclaration()
    {
        var (session, symbols) = Loaded();
        var id = "M:Fresh.Hello.Text";

        var first = symbols.References(id, 1);
        var second = symbols.References(id, 1, first.NextCursor);

        first.Count.ShouldBe(2);
        first.References.Length.ShouldBe(1);
        first.Truncated.ShouldBeTrue();
        second.References.Length.ShouldBe(1);
        second.NextCursor.ShouldBeNull();

        // The two pages are two different places, not the same one twice.
        first.References[0].At.ShouldNotBe(second.References[0].At);
    }

    [Fact]
    public void ShouldSearchTheCommentOfADeclarationOnlyWhenAsked()
    {
        var (session, symbols) = Loaded();

        // The word is in the comment of Hello and in no name, so the default search does not find it:
        // a search by name is what a caller gets unless it says otherwise.
        symbols.Find("greeting", 50).Symbols.ShouldBeEmpty();

        var documented = symbols.Find("greeting", 50, null, inDocumentation: true);

        documented.Symbols.Select(symbol => symbol.Id).ShouldBe(["T:Fresh.Hello"]);
        documented.Symbols[0].Documentation.ShouldBe("One greeting.");
    }

    private (IWorkspaceSession Session, ISymbolQuery Symbols) Loaded()
    {
        var directory = new FreshDirectory("Fresh", Source);
        _directories.Add(directory);
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return (session, new SymbolQuery(services, session, new MapIndex(directory.Root, services)));
    }

    /// <summary>The directories this test created, removed when it is done with them.</summary>
    private readonly System.Collections.Generic.List<FreshDirectory> _directories = new();

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            directory.Dispose();
        }

        _directories.Clear();
    }

    /// <summary>A project of one source file, in a directory of its own.</summary>
    private sealed class FreshDirectory : IDisposable
    {
        private readonly string _root;

        public FreshDirectory(string name, string source)
        {
            _root = Path.Combine(Path.GetTempPath(), "ai-assist-symbols-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            File.WriteAllText(
                Path.Combine(_root, name + ".csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
                + "  <PropertyGroup>\n"
                + "    <TargetFramework>net11.0</TargetFramework>\n"
                + "    <Nullable>enable</Nullable>\n"
                + "    <ImplicitUsings>disable</ImplicitUsings>\n"
                + "  </PropertyGroup>\n"
                + "</Project>\n");
            File.WriteAllText(Path.Combine(_root, "Hello.cs"), source);
        }

        public string Root => _root;

        public void Dispose()
        {
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }
    }
}
