using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// A session that serves a referencing project and the project it references. The referenced project
/// sorts after its consumer, so the consumer compilation is asked about a declaration of the library
/// first; an answer about a declaration of the library must still describe the library itself and its
/// syntax, not the metadata view the consumer holds.
/// </summary>
public class MultiProjectSessionTests : IDisposable
{
    private const string LibSource =
        "namespace Fresh.Lib\n"
        + "{\n"
        + "    public class Widget\n"
        + "    {\n"
        + "        public virtual int Size() => Other();\n"
        + "\n"
        + "        private int Other() => 1;\n"
        + "    }\n"
        + "\n"
        + "    public interface IThing\n"
        + "    {\n"
        + "        int Size();\n"
        + "    }\n"
        + "\n"
        + "    public class BigWidget : Widget, IThing\n"
        + "    {\n"
        + "        public override int Size() => 2;\n"
        + "    }\n"
        + "}\n";

    private const string AppSource =
        "using Fresh.Lib;\n"
        + "\n"
        + "namespace Fresh.App\n"
        + "{\n"
        + "    public static class Program\n"
        + "    {\n"
        + "        public static int Main()\n"
        + "        {\n"
        + "            var widget = new Widget();\n"
        + "            return widget.Size();\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldFollowTheCallsOfADeclarationDeclaredInAReferencedProject()
    {
        var (semantic, _, _) = Loaded();

        var result = semantic.CallGraph("M:Fresh.Lib.Widget.Size~System.Int32", 2);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Reason.ShouldNotContain("SyntaxTree");
        result.Calls.Select(call => call.CalleeSignature).ShouldContain("private int Other()");
    }

    [Fact]
    public void ShouldFindTheDerivedTypesOfATypeDeclaredInAReferencedProject()
    {
        var (_, symbols, _) = Loaded();

        var result = symbols.Hierarchy("T:Fresh.Lib.Widget", 50);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.DerivedTypes.Select(entry => entry.Id).ShouldContain("T:Fresh.Lib.BigWidget");
    }

    [Fact]
    public void ShouldFindTheImplementationOfAMemberDeclaredInAReferencedProject()
    {
        var (semantic, _, _) = Loaded();

        var result = semantic.Overrides("M:Fresh.Lib.IThing.Size~System.Int32");

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Entries.Select(entry => entry.Id).ShouldContain("M:Fresh.Lib.BigWidget.Size~System.Int32");
    }

    private (IRoslynQuery Semantic, ISymbolQuery Symbols, string Root) Loaded()
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-multi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _roots.Add(root);

        // The names are chosen on purpose: App sorts before Lib, so the referencing project is the
        // first compilation a lookup by documentation id visits.
        Project(root, "Lib", LibSource);
        Project(root, "App", AppSource, "..\\Lib\\Lib.csproj");

        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load(null, CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);
        loaded.Projects.Count(project => project.Loaded).ShouldBe(2);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (new RoslynQuery(services, session, symbols), symbols, root);
    }

    private static void Project(string root, string name, string source, params string[] references)
    {
        var directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);

        var items = string.Empty;
        foreach (var reference in references)
        {
            items += "    <ProjectReference Include=\"" + reference + "\"/>\n";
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
                // A build may still hold a file of the project on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }
}
