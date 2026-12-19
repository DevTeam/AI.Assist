using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The declaration at a position and the generation an answer describes. Two things are proved here
/// that the rest of the answers rely on: a position resolves to the member a reader sees under the
/// caret, and an answer says that its code moved on only when a file really changed.
/// </summary>
public class SymbolAtTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text()\n"
        + "        {\n"
        + "            return \"hi\";\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private const string Documented =
        "using System;\n"
        + "namespace Fresh\n"
        + "{\n"
        + "    /// <summary>A formatter of orders.</summary>\n"
        + "    public interface IFormatter\n"
        + "    {\n"
        + "        /// <summary>Formats an order.</summary>\n"
        + "        /// <param name=\"order\">The order to print.</param>\n"
        + "        string Format(string order);\n"
        + "    }\n"
        + "\n"
        + "    /// <summary>A text formatter.</summary>\n"
        + "    public sealed class TextFormatter : IFormatter\n"
        + "    {\n"
        + "        /// <inheritdoc/>\n"
        + "        public string Format(string order) => order;\n"
        + "\n"
        + "        [Obsolete(\"Use Format.\")]\n"
        + "        public string Print(string order) => order;\n"
        + "    }\n"
        + "}\n";

    private readonly System.Collections.Generic.List<string> _roots = new();

    [Fact]
    public void ShouldResolveTheDeclarationAtItsName()
    {
        var (session, symbols, root) = Loaded();

        // Line 5 holds the signature, and column 23 is the name `Text` in it.
        var result = symbols.At("Hello.cs", 5, 23);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Symbol.ShouldNotBeNull();
        result.Symbol!.Id.ShouldBe("M:Fresh.Hello.Text~System.String");
        result.Symbol.Signature.ShouldBe("public string Text()");
        result.Symbol.File.ShouldBe("Hello.cs");
        result.Symbol.Span.ShouldMatch(@"^\d+:\d+-\d+:\d+$");
        result.At.ShouldBe("5:23");
        result.Text.ShouldBe("public string Text()");
    }

    [Fact]
    public void ShouldNameTheTypeThatContainsThePosition()
    {
        var (session, symbols, root) = Loaded();

        // Inside the body of Text: the member is Text and the declaration around it is the type.
        var result = symbols.At("Hello.cs", 7, 20);

        result.Symbol.ShouldNotBeNull();
        result.Symbol!.Id.ShouldBe("M:Fresh.Hello.Text~System.String");
        result.Enclosing.ShouldNotBeNull();
        result.Enclosing!.Id.ShouldBe("T:Fresh.Hello");
        result.Enclosing.Kind.ShouldBe("class");
    }

    [Fact]
    public void ShouldSayThatAPositionOutsideEveryDeclarationHoldsNone()
    {
        var (session, symbols, root) = Loaded();

        // The namespace line declares no member, so the answer says so instead of picking a neighbour.
        var result = symbols.At("Hello.cs", 1, 1);

        result.Symbol.ShouldBeNull();
        result.Reason.ShouldContain("no declaration");
    }

    [Fact]
    public void ShouldSayWhenNoLoadedProjectCompilesTheFile()
    {
        var (session, symbols, root) = Loaded();

        var result = symbols.At("Elsewhere.cs", 1, 1);

        // A path that no project compiles is not guessed at: a session names the file it could not find.
        result.Symbol.ShouldBeNull();
        result.Reason.ShouldContain("Elsewhere.cs");
    }

    [Fact]
    public void ShouldSayThatAPositionNeedsALoadedProject()
    {
        var root = Directory("Fresh", Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));

        var result = symbols.At("Hello.cs", 5, 23);

        // A map holds spans and not the syntax behind them, so a position cannot be resolved from it.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Symbol.ShouldBeNull();
    }

    [Fact]
    public void ShouldRefuseAPositionThatIsNotOneBased()
    {
        var (session, symbols, root) = Loaded();

        Should.Throw<ArgumentException>(() => symbols.At("Hello.cs", 0, 1));
        Should.Throw<ArgumentException>(() => symbols.At("Hello.cs", 1, 0));
    }

    [Fact]
    public void ShouldNumberEachLoadWithItsOwnGeneration()
    {
        var (session, symbols, root) = Loaded();

        var first = session.Generation;
        var answer = symbols.Find("Hello", 50);

        // An answer names the generation it came from, which is how a caller tells whether two answers
        // describe the same code without comparing them field by field.
        answer.Generation.ShouldBe(first);
        first.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void ShouldNotCallAnAnswerStaleWhileTheFilesAreUnchanged()
    {
        var (session, symbols, root) = Loaded();

        var answer = symbols.Find("Hello", 50);

        // Nothing was touched, so a caller must not be told to reload: a flag that is always set is a
        // flag a caller learns to ignore.
        answer.Stale.ShouldBeFalse();
        answer.Reason.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldCallAnAnswerStaleAfterASourceFileChanged()
    {
        var (session, symbols, root) = Loaded();

        var before = symbols.Find("Hello", 50);
        before.Stale.ShouldBeFalse();

        // A real edit, written to the file the compilation was built from. The compilation still holds
        // the old text, and the answer says so instead of pretending to describe the current code.
        File.WriteAllText(Path.Combine(root, "Hello.cs"), Source + "\n// edited\n");

        var after = symbols.Find("Hello", 50);
        after.Stale.ShouldBeTrue();
        after.Reason.ShouldContain("session_load");
    }

    [Fact]
    public void ShouldCallAnAnswerStaleAfterASourceFileIsDeleted()
    {
        var (session, symbols, root) = Loaded();

        File.Delete(Path.Combine(root, "Hello.cs"));

        // A deleted file is a change as well: the compilation holds code that is no longer on disk.
        var answer = symbols.Find("Hello", 50);
        answer.Stale.ShouldBeTrue();
    }

    [Fact]
    public void ShouldGoBackToFreshAfterTheCodeIsLoadedAgain()
    {
        var (session, symbols, root) = Loaded();

        File.WriteAllText(Path.Combine(root, "Hello.cs"), Source + "\n// edited\n");
        symbols.Find("Hello", 50).Stale.ShouldBeTrue();

        var reloaded = session.Load("Fresh", CancellationToken.None);
        reloaded.Tier.ShouldBe(SessionTiers.Compilation, reloaded.Reason);

        var answer = symbols.Find("Hello", 50);
        answer.Stale.ShouldBeFalse();
        answer.Generation.ShouldBeGreaterThan(1);
    }

    [Fact]
    public void ShouldDescribeTheDeclarationAtAPositionWithItsComment()
    {
        var (_, symbols, _) = Loaded(Documented);

        // Line 16 is the name of Format in TextFormatter, and an <inheritdoc/> there is resolved to the
        // interface member: a card that carried an empty description would hide the comment that exists.
        var result = symbols.At("Hello.cs", 16, 23);

        result.Symbol.ShouldNotBeNull();
        result.Symbol!.Documentation.ShouldStartWith("Formats an order.");
        result.Symbol.Documentation.ShouldContain("Params: order — The order to print.");

        // The member that contains the position is the type, and its own comment travels with it.
        result.Enclosing.ShouldNotBeNull();
        result.Enclosing!.Documentation.ShouldBe("A text formatter.");
    }

    [Fact]
    public void ShouldReportAnObsoleteDeclarationAsOne()
    {
        var (_, symbols, _) = Loaded(Documented);

        // Line 19 is the name of Print, which carries [Obsolete]. The map records this as `isObsolete`,
        // and a card that always said false would disagree with a line of the same declaration.
        var result = symbols.At("Hello.cs", 19, 23);

        result.Symbol.ShouldNotBeNull();
        result.Symbol!.Name.ShouldBe("Print");
        result.Symbol.IsObsolete.ShouldBeTrue();

        var current = symbols.At("Hello.cs", 16, 23);
        current.Symbol!.IsObsolete.ShouldBeFalse();
    }

    private (IWorkspaceSession Session, ISymbolQuery Symbols, string Root) Loaded(string? source = null)
    {
        var root = Directory("Fresh", source ?? Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return (session, new SymbolQuery(services, session, new MapIndex(root, services)), root);
    }

    /// <summary>One project of one source file, removed when the test class is done with it.</summary>
    private string Directory(string name, string source)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-at-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        _roots.Add(root);

        File.WriteAllText(
            Path.Combine(root, name + ".csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(root, "Hello.cs"), source);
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
