using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The two relations a compiler knows and a map cannot: what a body calls, and what implements or
/// overrides a declaration. Both are read from a bound compilation, so both say they need one.
/// </summary>
public class CallGraphTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public interface IShape\n"
        + "    {\n"
        + "        int Area();\n"
        + "    }\n"
        + "\n"
        + "    public class Shape : IShape\n"
        + "    {\n"
        + "        public virtual int Area() => 0;\n"
        + "\n"
        + "        public int Describe()\n"
        + "        {\n"
        + "            return Area() + Other();\n"
        + "        }\n"
        + "\n"
        + "        private int Other() => 1;\n"
        + "    }\n"
        + "\n"
        + "    public sealed class Square : Shape\n"
        + "    {\n"
        + "        public override int Area() => 4;\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldFollowTheCallsOfABodyToTheDepthAsked()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.CallGraph("M:Fresh.Shape.Describe~System.Int32", 1);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Signature.ShouldBe("public int Describe()");
        result.Calls.Length.ShouldBe(2);

        // Both calls are local, so both are followed; the answer names the member that binds, which is the
        // virtual Area and not the interface one, and it names Other beside it.
        result.Calls.Select(call => call.CalleeSignature)
            .ShouldContain("public virtual int Area()");
        result.Calls.Select(call => call.CalleeSignature)
            .ShouldContain("private int Other()");
        result.Calls.All(call => call.IsLocal).ShouldBeTrue();
        result.Calls.All(call => call.Depth == 1).ShouldBeTrue();
    }

    [Fact]
    public void ShouldNameTheFileAndTheSpanOfEveryCall()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.CallGraph("M:Fresh.Shape.Describe~System.Int32", 1);

        result.Calls.All(call => call.File == "Hello.cs").ShouldBeTrue();
        result.Calls.All(call => System.Text.RegularExpressions.Regex.IsMatch(call.Span, @"^\d+:\d+-\d+:\d+$"))
            .ShouldBeTrue();
    }

    [Fact]
    public void ShouldReportACallIntoAPackageAndNotFollowIt()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Writer\n"
            + "    {\n"
            + "        public int Length() => System.Math.Abs(-1);\n"
            + "    }\n"
            + "}\n");

        var result = semantic.CallGraph("M:Fresh.Writer.Length~System.Int32", 3);

        // A call into a framework is a real call: it is reported, and it ends the walk because there is no
        // body of the package in this repository to follow.
        result.Calls.Length.ShouldBe(1);
        result.Calls[0].IsLocal.ShouldBeFalse();
        result.Calls[0].Callee.ShouldContain("Abs");
    }

    [Fact]
    public void ShouldSayThatTheWalkStoppedAtTheDepthBound()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Chain\n"
            + "    {\n"
            + "        public int First() => Second();\n"
            + "\n"
            + "        public int Second() => Third();\n"
            + "\n"
            + "        public int Third() => 3;\n"
            + "    }\n"
            + "}\n");

        var one = semantic.CallGraph("M:Fresh.Chain.First~System.Int32", 1);
        var two = semantic.CallGraph("M:Fresh.Chain.First~System.Int32", 2);

        // The depth is a bound of the answer and not of the code: a caller that sees truncated knows that
        // a larger depth would reach further.
        one.Calls.Length.ShouldBe(1);
        one.Truncated.ShouldBeTrue();
        two.Calls.Length.ShouldBe(2);
        two.Calls.Any(call => call.Depth == 2).ShouldBeTrue();
        two.Truncated.ShouldBeFalse();
    }

    [Fact]
    public void ShouldCapTheDepthAtFive()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.CallGraph("M:Fresh.Shape.Describe~System.Int32", 100);

        // A walk that a caller asked to make unbounded is a walk that could cost the answer of a whole
        // solution; the cap is stated in the answer instead.
        result.Depth.ShouldBe(5);
    }

    [Fact]
    public void ShouldSayThatACallGraphNeedsALoadedProject()
    {
        var root = Directory(Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var semantic = new RoslynQuery(services, session, symbols);

        var result = semantic.CallGraph("M:Fresh.Shape.Describe~System.Int32", 2);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNameAMemberThatNoLoadedProjectDeclares()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.CallGraph("M:Fresh.Missing.Run~System.Int32", 2);

        result.Reason.ShouldContain("M:Fresh.Missing.Run");
        result.Calls.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReportWhatImplementsAnInterfaceMember()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.Overrides("M:Fresh.IShape.Area~System.Int32");

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.IsAbstractOrInterface.ShouldBeTrue();

        // The compiler resolves the implementation of an interface member, so the answer names the member
        // of Shape and not every member called Area in the repository.
        result.Entries.ShouldContain(entry =>
            entry.Id == "M:Fresh.Shape.Area~System.Int32" && entry.Relation.StartsWith("implements", StringComparison.Ordinal));
        result.Entries.ShouldContain(entry => entry.Relation == "implementsImplicitly");
    }

    [Fact]
    public void ShouldReportWhatOverridesAMemberAndWhatItOverrides()
    {
        var (_, semantic, _) = Loaded(Source);

        var overriddenBy = semantic.Overrides("M:Fresh.Shape.Area~System.Int32");
        overriddenBy.Entries.ShouldContain(entry =>
            entry.Id == "M:Fresh.Square.Area~System.Int32" && entry.Relation == "overrides");

        // The same relation read from the other end: a caller that asks about the override wants the member
        // it overrides, which is the question a diff asks.
        var overrides = semantic.Overrides("M:Fresh.Square.Area~System.Int32");
        overrides.Entries.ShouldContain(entry =>
            entry.Id == "M:Fresh.Shape.Area~System.Int32" && entry.Relation == "overridden");
    }

    [Fact]
    public void ShouldReportTheTypesThatDeriveFromOrImplementOne()
    {
        var (_, semantic, _) = Loaded(Source);

        var derived = semantic.Overrides("T:Fresh.Shape");
        derived.Entries.ShouldContain(entry => entry.Id == "T:Fresh.Square" && entry.Relation == "derives");

        var implemented = semantic.Overrides("T:Fresh.IShape");
        implemented.Entries.ShouldContain(entry => entry.Id == "T:Fresh.Shape" && entry.Relation == "implements");
    }

    [Fact]
    public void ShouldSayThatNothingOverridesAMemberOfASealedType()
    {
        var (_, semantic, _) = Loaded(Source);

        var result = semantic.Overrides("M:Fresh.Shape.Other~System.Int32");

        // A private member of a class nobody derives from has no other end of the relation, and the answer
        // says that instead of returning an empty list without a word.
        result.Entries.ShouldBeEmpty();
        result.Reason.ShouldContain("No member");
    }

    [Fact]
    public void ShouldSayThatAnOverridesAnswerNeedsALoadedProject()
    {
        var root = Directory(Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var semantic = new RoslynQuery(services, session, symbols);

        var result = semantic.Overrides("T:Fresh.Shape");

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNarrowTheDiagnosticsOfTheProjectsToARuleAndASeverity()
    {
        var services = new TestServices();
        var root = Directory(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Broken\n"
            + "    {\n"
            + "        public int Missing() => Undeclared;\n"
            + "    }\n"
            + "}\n");
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));

        var all = symbols.Diagnostics(null, 200);
        var errors = symbols.Diagnostics(null, 200, severity: "error");
        var rule = symbols.Diagnostics(null, 200, id: "CS0103");
        var none = symbols.Diagnostics(null, 200, id: "CS9999");

        // A filter narrows the answer and never widens it: every kept problem satisfies the filter, and a
        // rule that matched nothing gives an empty list instead of an error.
        all.Diagnostics.ShouldContain(item => item.Id == "CS0103");
        errors.Diagnostics.All(item => item.Severity == "error").ShouldBeTrue();
        rule.Diagnostics.ShouldContain(item => item.Id == "CS0103");
        rule.Diagnostics.All(item => item.Id == "CS0103").ShouldBeTrue();
        none.Diagnostics.ShouldBeEmpty();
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

    private string Directory(string source)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-calls-" + Guid.NewGuid().ToString("N"));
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

    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }
}
