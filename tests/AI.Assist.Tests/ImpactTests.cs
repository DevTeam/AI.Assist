using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// What a change reaches, over three projects that really reference each other: a library, a middle
/// project that uses it, and a program that uses the library through the middle one and names neither.
/// </summary>
public class ImpactTests : IDisposable
{
    private const string Library =
        "namespace Base\n"
        + "{\n"
        + "    public static class Answer\n"
        + "    {\n"
        + "        public static int Value() => 42;\n"
        + "    }\n"
        + "}\n";

    private const string Middle =
        "namespace Base\n"
        + "{\n"
        + "    public static class MiddleUser\n"
        + "    {\n"
        + "        public static int Twice() => Answer.Value() * 2;\n"
        + "    }\n"
        + "}\n";

    private const string Program =
        "namespace Base\n"
        + "{\n"
        + "    public static class Top\n"
        + "    {\n"
        + "        public static int Once() => Answer.Value();\n"
        + "    }\n"
        + "}\n";

    private static readonly string[] Projects = ["Base", "Middle", "Top"];

    private readonly System.Collections.Generic.List<string> _roots = new();

    [Fact]
    public void ShouldNameTheProjectThatDeclaresTheDeclaration()
    {
        var query = Loaded();

        var result = query.Impact("M:Base.Answer.Value", 50);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.DeclaringProject.ShouldBe("Base");
        result.Signature.ShouldContain("Value");
    }

    [Fact]
    public void ShouldReachAProjectThatUsesTheDeclarationDirectly()
    {
        var query = Loaded();

        var result = query.Impact("M:Base.Answer.Value", 50);

        var middle = result.Projects.Single(entry => entry.Project == "Middle");
        middle.IsTest.ShouldBeFalse();
        middle.Uses.ShouldBe(1);
        middle.Files.ShouldBe(["Middle/Middle.cs"]);
    }

    [Fact]
    public void ShouldReachAProjectThatNamesOnlyAnIntermediateProject()
    {
        var query = Loaded();

        var result = query.Impact("M:Base.Answer.Value", 50);

        // Top references Middle and never Base, yet it compiles a call to Base.Answer.Value, so a change
        // to the library reaches it. It is the case a reader misses when it looks at project references
        // one level deep.
        var top = result.Projects.Single(entry => entry.Project == "Top");
        top.Via.ShouldBe(["Base", "Middle", "Top"]);
        top.Via.Length.ShouldBe(3);
        top.Uses.ShouldBe(1);
    }

    [Fact]
    public void ShouldPutTheNearestProjectFirst()
    {
        var query = Loaded();

        var result = query.Impact("M:Base.Answer.Value", 50);

        // The chain of Top is longer, so Middle comes first: that is the order in which a change breaks
        // the build, and the order in which a reader would fix it.
        result.Projects[0].Project.ShouldBe("Middle");
        result.Projects[1].Project.ShouldBe("Top");
        result.Projects[0].Via.Length.ShouldBeLessThan(result.Projects[1].Via.Length);
    }

    [Fact]
    public void ShouldNotCountTheDeclaringProjectAgainstItself()
    {
        var query = Loaded();

        var result = query.Impact("M:Base.Answer.Value", 50);

        result.Projects.Select(entry => entry.Project).ShouldNotContain("Base");
        result.Searched.ShouldContain("Base");
    }

    [Fact]
    public void ShouldSayThatTheAnswerCoversOnlyTheLoadedProjects()
    {
        var query = Loaded();

        var result = query.Impact("M:Base.Answer.Value", 50);

        // A caller must be able to tell an answer that found nothing from an answer that could not look,
        // so the reason names the two things it cannot see.
        result.Reason.ShouldContain("reflection");
        result.Reason.ShouldContain("not loaded");
    }

    [Fact]
    public void ShouldPageTheProjects()
    {
        var query = Loaded();

        var first = query.Impact("M:Base.Answer.Value", 1);
        var second = query.Impact("M:Base.Answer.Value", 1, first.NextCursor);

        first.Projects.Length.ShouldBe(1);
        first.Count.ShouldBe(2);
        first.Truncated.ShouldBeTrue();
        second.Projects[0].Project.ShouldNotBe(first.Projects[0].Project);
        second.NextCursor.ShouldBeNull();
    }

    [Fact]
    public void ShouldRecogniseATestProjectByItsReferenceAndNotByItsName()
    {
        // A project named Checker that references a test framework is a test project, and a project
        // named Tests that references nothing is not: the name of a project says nothing about it.
        var query = Loaded(withTestProject: true);

        var result = query.Impact("M:Base.Answer.Value", 50);

        var checker = result.Projects.Single(entry => entry.Project == "Checker");
        checker.IsTest.ShouldBeTrue();
        result.Tests.ShouldBe(1);
    }

    [Fact]
    public void ShouldSayThatTheImpactOfAnUnknownDeclarationIsUnknown()
    {
        var query = Loaded();

        var result = query.Impact("M:No.Such.Method", 50);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("no project this session loaded");
        result.Projects.ShouldBeEmpty();
    }

    private ISymbolQuery Loaded(bool withTestProject = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-impact-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _roots.Add(root);

        Project(root, "Base", Library);
        Project(root, "Middle", Middle, ("Base", "Base"));
        Project(root, "Top", Program, ("Middle", "Middle"));

        if (withTestProject)
        {
            // The reference points at an assembly the test run already has, so the project resolves it
            // without a restore and the detection is exercised by a real reference.
            var framework = Path.Combine(AppContext.BaseDirectory, "xunit.assert.dll");
            var checker = Path.Combine(root, "Checker");
            Directory.CreateDirectory(checker);
            File.WriteAllText(
                Path.Combine(checker, "Checker.csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
                + "  <PropertyGroup>\n"
                + "    <TargetFramework>net11.0</TargetFramework>\n"
                + "    <Nullable>enable</Nullable>\n"
                + "    <ImplicitUsings>disable</ImplicitUsings>\n"
                + "  </PropertyGroup>\n"
                + "  <ItemGroup>\n"
                + "    <ProjectReference Include=\"..\\Base\\Base.csproj\"/>\n"
                + "    <Reference Include=\"xunit.assert\">\n"
                + "      <HintPath>" + framework + "</HintPath>\n"
                + "    </Reference>\n"
                + "  </ItemGroup>\n"
                + "</Project>\n");
            File.WriteAllText(Path.Combine(checker, "Checker.cs"), "namespace Base { public static class Check { public static int Run() => Answer.Value(); } }\n");
        }

        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load(null, CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);
        loaded.Projects.Count(project => project.Loaded).ShouldBe(Projects.Length + (withTestProject ? 1 : 0));

        return new SymbolQuery(services, session, new MapIndex(root, services));
    }

    /// <summary>
    /// One project of one source file, in a directory of its own. Each project has its own directory
    /// because the default glob of the SDK collects every file below a project, so three projects in
    /// one directory would all compile the same three files and every name would bind to the copy of
    /// its own assembly rather than to the reference.
    /// </summary>
    private static void Project(string root, string name, string source, params (string Name, string Path)[] references)
    {
        var directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);

        var items = string.Empty;
        foreach (var reference in references)
        {
            items += "    <ProjectReference Include=\"..\\" + reference.Path + "\\" + reference.Name + ".csproj\"/>\n";
        }

        File.WriteAllText(
            Path.Combine(directory, name + ".csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + (items.Length == 0 ? string.Empty : "  <ItemGroup>\n" + items + "  </ItemGroup>\n")
            + "</Project>\n");
        File.WriteAllText(Path.Combine(directory, name + ".cs"), source);
    }

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }
}
