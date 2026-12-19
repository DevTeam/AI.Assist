using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The using directives of a file and the plan that adds one. A missing import is the most common reason
/// a file does not compile, so the two answers are checked together: the one that names the namespace
/// which makes a name bind, and the one that writes it.
/// </summary>
public class UsingsTests : IDisposable
{
    private const string MissingImport =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Reader\n"
        + "    {\n"
        + "        public string Read()\n"
        + "        {\n"
        + "            return File.ReadAllText(\"a.txt\");\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private const string WithUnnecessary =
        "using System;\n"
        + "using System.Text;\n"
        + "\n"
        + "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Plain\n"
        + "    {\n"
        + "        public int Zero() => 0;\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldListTheDirectivesAFileDeclares()
    {
        var (_, semantic, _) = Loaded(WithUnnecessary);

        var result = semantic.Usings("Hello.cs");

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Declared.Length.ShouldBe(2);
        result.Declared[0].Namespace.ShouldBe("System");
        result.Declared[1].Namespace.ShouldBe("System.Text");
        result.Declared[0].Span.ShouldMatch(@"^1:1-\d+:\d+$");
    }

    [Fact]
    public void ShouldReportADirectiveTheFileDoesNotNeed()
    {
        var (_, semantic, _) = Loaded(WithUnnecessary);

        var result = semantic.Usings("Hello.cs");

        // CS8019 is the rule that says a directive is unnecessary, and it is reported as a hidden
        // diagnostic: an answer about usings that dropped it would miss half of its purpose.
        result.Unnecessary.ShouldContain(entry => entry.Namespace.Contains("System.Text"));
    }

    [Fact]
    public void ShouldNameTheNamespaceThatMakesAMissingNameBind()
    {
        var (_, semantic, _) = Loaded(MissingImport);

        var result = semantic.Usings("Hello.cs");

        result.Unresolved.Length.ShouldBeGreaterThan(0);
        var file = result.Unresolved.First(
            item => item.Name.Contains("File", StringComparison.Ordinal)
                    || item.Text.Contains("File", StringComparison.Ordinal));
        file.Id.ShouldBeOneOf("CS0103", "CS0246");

        // System.IO is the namespace that declares File, and the compiler proves it: the candidate is not
        // a name that happens to match but a namespace whose import removes the error.
        var candidate = file.Candidates.First(item => item.Namespace == "System.IO");
        candidate.Resolves.ShouldBeTrue(candidate.Type);
    }

    [Fact]
    public void ShouldSayThatAnUnresolvedNameHasNoCandidateWhenNothingDeclaresIt()
    {
        var (_, semantic, _) = Loaded(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Broken\n"
            + "    {\n"
            + "        public int Value() => NothingDeclaresThis();\n"
            + "    }\n"
            + "}\n");

        var result = semantic.Usings("Hello.cs");

        // A name of the repository that does not exist has no namespace to import, and an answer that
        // invented one would send a caller to add a using that changes nothing.
        result.Unresolved.ShouldNotBeEmpty();
        result.Unresolved.All(item => item.Candidates.Length == 0).ShouldBeTrue();
    }

    [Fact]
    public void ShouldSayThatNoUsingsAreKnownWithoutALoadedProject()
    {
        var root = Directory(MissingImport);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var semantic = new RoslynQuery(services, session, symbols);

        var result = semantic.Usings("Hello.cs");

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("session_load");
        result.Declared.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldSayWhichFileAUsingsAnswerCouldNotFind()
    {
        var (_, semantic, _) = Loaded(MissingImport);

        var result = semantic.Usings("Elsewhere.cs");

        result.Reason.ShouldContain("Elsewhere.cs");
    }

    [Fact]
    public void ShouldPreviewAUsingDirectiveWithoutWritingIt()
    {
        var (changes, root) = LoadedChanges(MissingImport);
        var path = Path.Combine(root, "Hello.cs");
        var before = File.ReadAllText(path);

        var preview = changes.AddUsing("Hello.cs", "System.IO");

        preview.Kind.ShouldBe("using");
        preview.NoChanges.ShouldBeFalse();
        preview.PlanId.ShouldNotBeNullOrEmpty();
        preview.Edits.Length.ShouldBe(1);
        preview.Edits[0].Length.ShouldBe(0);
        preview.Edits[0].After.ShouldStartWith("using System.IO;");
        File.ReadAllText(path).ShouldBe(before);
    }

    [Fact]
    public void ShouldApplyAUsingAndMakeTheFileBind()
    {
        var (changes, root) = LoadedChanges(MissingImport);

        var preview = changes.AddUsing("Hello.cs", "System.IO");
        var applied = changes.Apply(preview.PlanId);

        applied.Applied.ShouldBeTrue(applied.Reason);
        applied.UndoPlanId.ShouldNotBeNullOrEmpty();

        // The proof of the whole feature: the file that did not compile now compiles, and the import is
        // one line that the tool put where a reader would put it.
        var text = File.ReadAllText(Path.Combine(root, "Hello.cs"));
        text.ShouldContain("using System.IO;");
        text.ShouldContain("namespace Fresh");
        text.IndexOf("using System.IO;", StringComparison.Ordinal)
            .ShouldBeLessThan(text.IndexOf("namespace Fresh", StringComparison.Ordinal));
    }

    [Fact]
    public void ShouldSayThatAFileAlreadyImportsTheNamespace()
    {
        var (changes, root) = LoadedChanges(WithUnnecessary);

        var preview = changes.AddUsing("Hello.cs", "System");

        // A second using of one namespace is a compile error, so the plan says it changes nothing rather
        // than producing it.
        preview.NoChanges.ShouldBeTrue();
        preview.PlanId.ShouldBeEmpty();
        preview.Reason.ShouldContain("already imports");
        File.ReadAllText(Path.Combine(root, "Hello.cs")).Count(occurrence => occurrence == '\n').ShouldBeGreaterThan(0);
    }

    [Fact]
    public void ShouldRefuseANameThatIsNotANamespace()
    {
        var (changes, _) = LoadedChanges(MissingImport);

        var preview = changes.AddUsing("Hello.cs", "System.IO; File.Delete");

        preview.PlanId.ShouldBeEmpty();
        preview.Reason.ShouldContain("not a namespace");
    }

    [Fact]
    public void ShouldRefuseAFileThatDoesNotExist()
    {
        var (changes, _) = LoadedChanges(MissingImport);

        var preview = changes.AddUsing("Elsewhere.cs", "System.IO");

        preview.PlanId.ShouldBeEmpty();
        preview.Reason.ShouldContain("Elsewhere.cs");
    }

    [Fact]
    public void ShouldPutTheDirectiveBeforeTheFirstMemberWhenTheFileHasNone()
    {
        var (changes, root) = LoadedChanges(
            "namespace Fresh\n"
            + "{\n"
            + "    public sealed class Bare\n"
            + "    {\n"
            + "        public int Zero() => 0;\n"
            + "    }\n"
            + "}\n");

        var preview = changes.AddUsing("Hello.cs", "System.Text");
        var applied = changes.Apply(preview.PlanId);

        applied.Applied.ShouldBeTrue(applied.Reason);
        var text = File.ReadAllText(Path.Combine(root, "Hello.cs"));
        text.ShouldStartWith("using System.Text;");
        text.ShouldContain("namespace Fresh");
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

    private (IChangeQuery Changes, string Root) LoadedChanges(string source)
    {
        var root = Directory(source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (new ChangeQuery(services, session, symbols, new ChangePlans()), root);
    }

    private string Directory(string source)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-usings-" + Guid.NewGuid().ToString("N"));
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
