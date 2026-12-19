using System;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The family of a type, over a project that really is compiled. The source declares a chain, two
/// implementations of one interface and a type that only completes the chain through a base type.
/// </summary>
public class HierarchyTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public interface IShape\n"
        + "    {\n"
        + "        double Area();\n"
        + "    }\n"
        + "\n"
        + "    public abstract class Shape : IShape\n"
        + "    {\n"
        + "        public abstract double Area();\n"
        + "    }\n"
        + "\n"
        + "    public class Circle : Shape\n"
        + "    {\n"
        + "        public override double Area() => 3.14;\n"
        + "    }\n"
        + "\n"
        + "    public sealed class Square : Shape\n"
        + "    {\n"
        + "        public override double Area() => 4;\n"
        + "    }\n"
        + "\n"
        + "    public sealed class Bug : Circle\n"
        + "    {\n"
        + "    }\n"
        + "}\n";

    private readonly System.Collections.Generic.List<TemporaryDirectory> _directories = new();

    private const string Documented =
        "namespace Fresh\n"
        + "{\n"
        + "    /// <summary>A shape with an area. The rest of the comment is not part of the sentence.</summary>\n"
        + "    public interface IShape\n"
        + "    {\n"
        + "        double Area();\n"
        + "    }\n"
        + "\n"
        + "    /// <summary>A base shape.</summary>\n"
        + "    public abstract class Shape : IShape\n"
        + "    {\n"
        + "        public abstract double Area();\n"
        + "    }\n"
        + "\n"
        + "    /// <summary>A circle. It has a radius of one by default.</summary>\n"
        + "    public class Circle : Shape\n"
        + "    {\n"
        + "        public override double Area() => 3.14;\n"
        + "    }\n"
        + "}\n";

    [Fact]
    public void ShouldWalkTheChainOfBaseTypes()
    {
        var query = Loaded();

        var result = query.Hierarchy("T:Fresh.Circle", 50);

        result.Tier.ShouldBe(SessionTiers.Compilation, result.Reason);
        result.Kind.ShouldBe("class");
        result.BaseTypes.Select(entry => entry.Name).ShouldBe(["Shape"]);
        result.Interfaces.Select(entry => entry.Name).ShouldBe(["IShape"]);
    }

    [Fact]
    public void ShouldFindTheDerivedTypesAndTheirInterfaces()
    {
        var query = Loaded();

        var result = query.Hierarchy("T:Fresh.IShape", 50);

        // A type that implements the interface through its base type is still an implementation of it,
        // which is what a reader asks when it looks at an interface. Bug inherits Circle, so it
        // implements the interface too, three levels down.
        result.DerivedTypes.Select(entry => entry.Name).ShouldBe(["Bug", "Circle", "Shape", "Square"]);

        // Each entry of this repository names the file and the span a reader can open.
        var circle = result.DerivedTypes.Single(entry => entry.Name == "Circle");
        circle.File.ShouldBe("Shapes.cs");
        circle.Span.ShouldMatch(@"^\d+:\d+-\d+:\d+$");
        circle.Id.ShouldBe("T:Fresh.Circle");
    }

    [Fact]
    public void ShouldFindATypeThatOnlyInheritsIndirectly()
    {
        var query = Loaded();

        var result = query.Hierarchy("T:Fresh.Shape", 50);

        // Bug extends Circle, which extends Shape: a reader that asked for the family of Shape needs
        // Bug as well, or it would change a base type and miss a caller three levels down.
        result.DerivedTypes.Select(entry => entry.Name).ShouldBe(["Bug", "Circle", "Square"]);
    }

    [Fact]
    public void ShouldPageTheDerivedTypes()
    {
        var query = Loaded();

        var first = query.Hierarchy("T:Fresh.Shape", 1);
        var second = query.Hierarchy("T:Fresh.Shape", 1, first.NextCursor);

        first.DerivedTypes.Length.ShouldBe(1);
        first.Truncated.ShouldBeTrue();
        first.NextCursor.ShouldNotBeNull();

        second.DerivedTypes.Length.ShouldBe(1);
        second.DerivedTypes[0].Id.ShouldNotBe(first.DerivedTypes[0].Id);
    }

    [Fact]
    public void ShouldSayThatAFamilyIsUnknownWhenNothingIsLoaded()
    {
        var directory = new TemporaryDirectory("Shapes", Source, _directories);
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new FailingQuery());
        var query = new SymbolQuery(services, session, new MapIndex(directory.Root, services));

        var result = query.Hierarchy("T:Fresh.Circle", 50);

        // A family is a statement about code that is not in a map, so the answer says it is unknown
        // rather than reporting a type with no bases and no derived types.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("unknown");
        result.BaseTypes.ShouldBeEmpty();
        result.DerivedTypes.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldSayThatADeclarationThatIsNotATypeHasNoFamily()
    {
        var query = Loaded();

        var result = query.Hierarchy("M:Fresh.Circle.Area", 50);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldContain("not a type");
    }

    [Fact]
    public void ShouldCarryTheFirstSentenceOfTheCommentOfAType()
    {
        var query = Loaded(Documented);

        var result = query.Hierarchy("T:Fresh.Circle", 50);

        // The type the question is about, its base and its interface each carry one sentence: the rest
        // of a comment stays one get_symbol call away, and a list stays a list.
        result.Documentation.ShouldBe("A circle.");
        result.BaseTypes.Single().Documentation.ShouldBe("A base shape.");
        result.Interfaces.Single().Documentation.ShouldBe("A shape with an area.");
    }

    [Fact]
    public void ShouldTellATypeOfThisRepositoryFromOneThatIsNot()
    {
        var query = Loaded();

        var result = query.Hierarchy("T:Fresh.Circle", 50);

        // An undocumented type of this repository and a framework type are both empty here: a comment
        // of another assembly is not in the compilation, so nothing is invented for it.
        result.Documentation.ShouldBeEmpty();
        result.DerivedTypes.Single().Documentation.ShouldBeEmpty();
    }

    private ISymbolQuery Loaded()
    {
        var directory = new TemporaryDirectory("Shapes", Source, _directories);
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Shapes", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return new SymbolQuery(services, session, new MapIndex(directory.Root, services));
    }

    private ISymbolQuery Loaded(string source)
    {
        var directory = new TemporaryDirectory("Shapes", source, _directories);
        var services = new TestServices();
        var session = new WorkspaceSession(directory.Root, services, new ProjectQuery(new MsBuild()));
        var loaded = session.Load("Shapes", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        return new SymbolQuery(services, session, new MapIndex(directory.Root, services));
    }

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            directory.Dispose();
        }

        _directories.Clear();
    }

    /// <summary>The answer of a build that could not compile, so a session falls back to the map.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }

    /// <summary>One project of one source file, removed when the test class is done with it.</summary>
    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory(string name, string source, System.Collections.Generic.List<TemporaryDirectory> owner)
        {
            owner.Add(this);
            Root = Path.Combine(Path.GetTempPath(), "ai-assist-hierarchy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            File.WriteAllText(
                Path.Combine(Root, name + ".csproj"),
                "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
                + "  <PropertyGroup>\n"
                + "    <TargetFramework>net11.0</TargetFramework>\n"
                + "    <Nullable>enable</Nullable>\n"
                + "    <ImplicitUsings>disable</ImplicitUsings>\n"
                + "  </PropertyGroup>\n"
                + "</Project>\n");
            File.WriteAllText(Path.Combine(Root, "Shapes.cs"), source);
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }
    }
}
