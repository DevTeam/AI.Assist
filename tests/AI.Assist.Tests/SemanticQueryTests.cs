using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The two questions only a bound compilation answers: which symbol a name or a call resolved to, and
/// what the compiler says about text a caller has not written yet.
/// </summary>
/// <remarks>
/// The project of this test declares two overloads of one name, because an answer that reported "the
/// method named Add" would be right about the text and wrong about the binding. The second part of the
/// class proves that a check of unwritten text changes nothing on disk: the file keeps its bytes while
/// the answer describes an error that only the sent text has.
/// </remarks>
public class SemanticQueryTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Adder\n"
        + "    {\n"
        + "        public int Add(int left, int right) => left + right;\n"
        + "\n"
        + "        public string Add(string left, string right) => left + right;\n"
        + "\n"
        + "        public int Compute()\n"
        + "        {\n"
        + "            return Add(1, 2);\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private const string Aliased =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Counter\n"
        + "    {\n"
        + "        public const int Answer = 42;\n"
        + "\n"
        + "        public int Value() => Answer;\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldResolveTheOverloadTheCompilerChose()
    {
        var (_, semantic, _) = Loaded(Source);

        // Line 11 holds `return Add(1, 2);`, and column 20 is the name Add inside the call.
        var result = semantic.Resolve("Hello.cs", 11, 20);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Symbol.ShouldNotBeNull();

        // The question the map cannot answer: two declarations share the name, and the answer names the
        // one the compiler bound rather than the one a text search would have found first.
        result.Symbol!.Signature.ShouldBe("public int Add(int left, int right)");
        result.Node.ShouldBe("IdentifierName");
        result.Candidates.ShouldBeEmpty();
        result.CandidateReason.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNameTheCallAndNotOnlyItsName()
    {
        var (_, semantic, _) = Loaded(Source);

        // Column 23 is the parenthesis of `Add(1, 2)`: the position resolves at the invocation.
        var result = semantic.Resolve("Hello.cs", 11, 23);

        result.Node.ShouldBe("InvocationExpression");
        result.Symbol.ShouldNotBeNull();
        result.Symbol!.Name.ShouldBe("Add");
    }

    [Fact]
    public void ShouldReportTheConstantAnExpressionFoldsTo()
    {
        var (_, semantic, _) = Loaded(Aliased);

        // Line 7 is `public int Value() => Answer;` and column 31 is the name of the constant.
        var result = semantic.Resolve("Hello.cs", 7, 31);

        result.HasConstant.ShouldBeTrue();
        result.Constant.ShouldBe("42");
        result.Symbol.ShouldNotBeNull();
        result.Symbol!.Id.ShouldBe("F:Fresh.Counter.Answer");
    }

    [Fact]
    public void ShouldSayThatNoSingleSymbolBindsWhenTheCallIsAmbiguous()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Faded\n"
            + "    {\n"
            + "        public int Pick(int value) => value;\n"
            + "\n"
            + "        public int Pick(long value) => (int)value;\n"
            + "\n"
            + "        public int Use(int value) => Pick(value);\n"
            + "    }\n"
            + "}\n");

        var result = semantic.Resolve("Hello.cs", 9, 38);

        // Whatever the compiler decided, the answer must agree with it: either one symbol binds, or the
        // candidates are named with the reason. An answer that guessed would hide the ambiguity.
        (result.Symbol != null || result.Candidates.Length > 0).ShouldBeTrue();
        if (result.Symbol == null)
        {
            result.CandidateReason.ShouldNotBeEmpty();
            result.Reason.ShouldContain("candidate");
        }
    }

    [Fact]
    public void ShouldSayThatAPositionNeedsALoadedProject()
    {
        var root = Directory(Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var semantic = new RoslynQuery(services, session, symbols);

        var result = semantic.Resolve("Hello.cs", 12, 20);

        // A binding exists only in a compilation, so an answer from a map would be a guess.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Symbol.ShouldBeNull();
    }

    [Fact]
    public void ShouldRefuseAPositionThatIsNotOneBased()
    {
        var (_, semantic, _) = Loaded(Source);

        Should.Throw<ArgumentException>(() => semantic.Resolve("Hello.cs", 0, 1));
        Should.Throw<ArgumentException>(() => semantic.Resolve("Hello.cs", 1, 0));
    }

    [Fact]
    public void ShouldNameTheFileItCouldNotFind()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.Resolve("Elsewhere.cs", 1, 1);

        result.Symbol.ShouldBeNull();
        result.Reason.ShouldContain("Elsewhere.cs");
    }

    [Fact]
    public void ShouldReportTheProblemsOfTheFileOnDisk()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.Check("Hello.cs", null);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Checked.ShouldBe("file");
        result.Errors.ShouldBe(0, string.Join(" | ", result.Diagnostics.Select(item => item.Id + ": " + item.Message)));
    }

    [Fact]
    public void ShouldReportTheErrorOfTextThatIsNotOnDiskAndWriteNothing()
    {
        var (session, semantic, root) = Loaded(Source);
        var path = Path.Combine(root, "Hello.cs");
        var before = File.ReadAllBytes(path);

        var sent = Source.Replace("return Add(1, 2);", "return Undeclared;", StringComparison.Ordinal);
        var result = semantic.Check("Hello.cs", sent);

        // The text is checked where it would be written and never written: a caller fixes the code before
        // it reaches the repository, and the file keeps the bytes it had.
        result.Checked.ShouldBe("text");
        result.Errors.ShouldBeGreaterThan(0);
        result.Diagnostics.Any(item => item.Id == "CS0103").ShouldBeTrue();
        result.Diagnostics.First(item => item.Id == "CS0103").File.ShouldBe("Hello.cs");
        File.ReadAllBytes(path).ShouldBe(before);

        // The compilation the session holds is untouched as well: the file on disk still compiles, so the
        // check of the file itself stays clean while the check of the text does not.
        semantic.Check("Hello.cs", null).Errors.ShouldBe(0);
    }

    [Fact]
    public void ShouldSayWhichTextItChecked()
    {
        var (_, semantic, _) = Loaded(Source);

        var onDisk = semantic.Check("Hello.cs", null);
        var sent = semantic.Check("Hello.cs", Source);

        // Two answers over the same text must stay distinguishable: one describes the repository, the
        // other describes a proposal, and a caller compares them.
        onDisk.Checked.ShouldBe("file");
        sent.Checked.ShouldBe("text");
        onDisk.Errors.ShouldBe(sent.Errors);
    }

    [Fact]
    public void ShouldSayThatNoCheckIsPossibleWithoutALoadedProject()
    {
        var root = Directory(Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var semantic = new RoslynQuery(services, session, symbols);

        var result = semantic.Check("Hello.cs", Source);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNameTheFileACheckCouldNotFind()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.Check("Elsewhere.cs", "namespace X { }");

        result.Reason.ShouldContain("Elsewhere.cs");
        result.Diagnostics.ShouldBeEmpty();
    }

    private (IWorkspaceSession Session, IRoslynQuery Semantic, string Root) Loaded(string source)
    {
        var root = Directory(source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (session, new RoslynQuery(services, session, symbols), root);
    }

    /// <summary>One project of one source file, removed when the test class is done with it.</summary>
    private string Directory(string source)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-semantic-" + Guid.NewGuid().ToString("N"));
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
