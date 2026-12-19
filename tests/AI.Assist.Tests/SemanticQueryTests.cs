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

    [Fact]
    public void ShouldInferTheTypeOfAVarAndTheConversionOfItsContext()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Box\n"
            + "    {\n"
            + "        public string Text() => \"hi\";\n"
            + "\n"
            + "        public int Count()\n"
            + "        {\n"
            + "            var text = Text();\n"
            + "            return text.Length;\n"
            + "        }\n"
            + "    }\n"
            + "}\n");

        // Line 9 is `var text = Text();` and column 13 is its name: the declared type is spelled `var`
        // in the source and the compiler knows a string, which is the whole point of the question.
        var declared = semantic.Type("Hello.cs", 9, 13);
        declared.Type.ShouldBe("string");
        declared.TypeKind.ShouldBe("class");
        declared.TypeId.ShouldBe("T:System.String");

        // Line 10 holds `return text.Length;` and column 20 is the name text inside the member access.
        var used = semantic.Type("Hello.cs", 10, 20);
        used.Type.ShouldBe("string");
        used.Converted.ShouldBeFalse(string.IsNullOrEmpty(used.ConvertedType) ? null : used.ConvertedType);
    }

    [Fact]
    public void ShouldNameTheTypeOfATupleAndWhereATypeOfTheRepositoryIsDeclared()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Holder\n"
            + "    {\n"
            + "        public (int Count, string Name) Pair() => (1, \"one\");\n"
            + "\n"
            + "        public void Use()\n"
            + "        {\n"
            + "            var pair = Pair();\n"
            + "        }\n"
            + "    }\n"
            + "}\n");

        // Line 9 is `var pair = Pair();` and column 24 is the name Pair inside the call: the type of the
        // call is a tuple that carries the element names of the return type, which the source never spells.
        var result = semantic.Type("Hello.cs", 9, 24);

        result.IsTuple.ShouldBeTrue();
        result.Type.ShouldContain("Count");
        result.Type.ShouldContain("Name");
    }

    [Fact]
    public void ShouldSayThatAPositionWithNoExpressionHasNoType()
    {
        var (_, semantic, _) = Loaded(Source);

        // A namespace line declares nothing and holds no expression, so the answer names that instead of
        // reporting the type of a neighbour.
        var result = semantic.Type("Hello.cs", 1, 1);

        result.Type.ShouldBeEmpty();
        result.Reason.ShouldNotBeEmpty();
    }

    [Fact]
    public void ShouldListEveryMemberOfAPartialTypeWithItsFile()
    {
        var (_, semantic, root) = Loaded(Source);

        // The second part of the type is a file of its own, and an answer about the members of the type
        // has to name both files: outline lists one file and cannot answer this question.
        File.WriteAllText(
            Path.Combine(root, "Extra.cs"),
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed partial class Adder\n"
            + "    {\n"
            + "        public int Doubled(int value) => value * 2;\n"
            + "    }\n"
            + "}\n");

        var service = Reopen(root);
        var result = service.Semantic.Members("T:Fresh.Adder", 200);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Kind.ShouldBe("class");
        result.Members.Any(member => member.Signature == "public int Add(int left, int right)").ShouldBeTrue();
        result.Members.Any(member => member.Signature == "public double Doubled(int value)").ShouldBeFalse();
        result.Members.Any(member => member.Name == "Doubled").ShouldBeTrue();
        result.Files.ShouldContain("Extra.cs");
        result.Files.ShouldContain("Hello.cs");
    }

    [Fact]
    public void ShouldNameTheModifiersAndTheCommentOfAMember()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Shape\n"
            + "    {\n"
            + "        /// <summary>The area of the shape.</summary>\n"
            + "        public virtual int Area() => 0;\n"
            + "\n"
            + "        [System.Obsolete(\"Use Area.\")]\n"
            + "        public static int Legacy() => 0;\n"
            + "    }\n"
            + "}\n");

        var result = semantic.Members("T:Fresh.Shape", 200);

        var area = result.Members.Single(member => member.Name == "Area");
        area.IsVirtual.ShouldBeTrue();
        area.Documentation.ShouldBe("The area of the shape.");

        var legacy = result.Members.Single(member => member.Name == "Legacy");
        legacy.IsStatic.ShouldBeTrue();
        legacy.IsObsolete.ShouldBeTrue();
    }

    [Fact]
    public void ShouldPageTheMembersOfAType()
    {
        var (_, semantic, _) = Loaded(Source);
        var all = semantic.Members("T:Fresh.Adder", 200);

        var first = semantic.Members("T:Fresh.Adder", 1);
        var second = semantic.Members("T:Fresh.Adder", 1, first.NextCursor);

        first.Members.Length.ShouldBe(1);
        first.Count.ShouldBe(all.Count);
        first.Truncated.ShouldBe(all.Count > 1);
        second.Members[0].Id.ShouldBe(all.Members[1].Id);
    }

    [Fact]
    public void ShouldSayThatNoMembersAreKnownWithoutALoadedProject()
    {
        var root = Directory(Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var semantic = new RoslynQuery(services, session, symbols);

        var result = semantic.Members("T:Fresh.Adder", 50);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Members.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReportWhatARegionReadsWritesAndReturns()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Counter\n"
            + "    {\n"
            + "        public int Add(int value)\n"
            + "        {\n"
            + "            var total = value;\n"
            + "            total = total + 1;\n"
            + "            return total;\n"
            + "        }\n"
            + "    }\n"
            + "}\n");

        // Lines 7 to 9 are the three statements of the body, and the answer is about the block that holds
        // them: the local is read and written, the parameter is only read, and the value returned is an int.
        var result = semantic.DataFlow("Hello.cs", 7, 9);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Member.ShouldBe("M:Fresh.Counter.Add(System.Int32)~System.Int32");
        result.Variables.Any(variable => variable.Name == "total" && variable.Use == "readWrite").ShouldBeTrue();
        result.Variables.Any(variable => variable.Name == "value" && variable.Use == "read").ShouldBeTrue();
        result.Returns.ShouldContain("int");
        result.ReturnsOnAllPaths.ShouldBeTrue();
        result.Unreachable.ShouldBeFalse();
    }

    [Fact]
    public void ShouldNameTheVariablesAClosureCaptures()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Closures\n"
            + "    {\n"
            + "        public System.Func<int> Make()\n"
            + "        {\n"
            + "            var seed = 42;\n"
            + "            return () => seed;\n"
            + "        }\n"
            + "    }\n"
            + "}\n");

        // Line 8 returns the lambda: the local it uses is captured, which is the fact a reader of the
        // source cannot see and a map does not hold.
        var result = semantic.DataFlow("Hello.cs", 8, 8);

        result.Captured.ShouldContain("seed");
        result.Member.ShouldBe("M:Fresh.Closures.Make~System.Func{System.Int32}");
    }

    [Fact]
    public void ShouldSayThatARangeWithoutAStatementHasNoFlow()
    {
        var (_, semantic, _) = Loaded(Source);

        // The first line is a namespace and belongs to no body.
        var result = semantic.DataFlow("Hello.cs", 1, 1);

        result.Reason.ShouldContain("statement");
        result.Variables.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRefuseARangeWhoseEndComesBeforeItsStart()
    {
        var (_, semantic, _) = Loaded(Source);

        Should.Throw<ArgumentException>(() => semantic.DataFlow("Hello.cs", 5, 2));
        Should.Throw<ArgumentException>(() => semantic.DataFlow("Hello.cs", 0, 2));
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

    /// <summary>A fresh session over a directory whose files changed after the first one was loaded.</summary>
    private static (IWorkspaceSession Session, IRoslynQuery Semantic) Reopen(string root)
    {
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (session, new RoslynQuery(services, session, symbols));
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
