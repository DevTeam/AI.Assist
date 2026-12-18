using System.Collections.Generic;
using System.IO;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// A project built for several target frameworks compiles into one intermediate directory per
/// framework, and the code of each framework is different: a <c>#if NET8_0</c> branch, a reference
/// that only one framework resolves, a member the compiler removes as obsolete. The map of one
/// project is therefore a map per framework, and a map that keeps the last framework built is wrong
/// about the other one without saying so.
/// </summary>
public class MultiFrameworkTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldKeepOneMapPerFrameworkOfAProject()
    {
        using var repo = new TempRepo();
        var net8 = Write(repo, "net8.0", "T:Sample.Core.Order");
        var netStandard = Write(repo, "netstandard2.0", "T:Sample.Core.Legacy");

        var directories = _services.MapWriter.EnumerateWorkDirectories(repo.Root);
        directories.Count.ShouldBe(2);

        var map = _services.Aggregator.Aggregate(new[] { net8, netStandard }, "rev");
        map.Projects.Count.ShouldBe(2);
        map.Projects[0].Project.ShouldBe("Sample.Core");
        map.Projects[0].Framework.ShouldBe("net8.0");
        map.Projects[1].Framework.ShouldBe("netstandard2.0");

        var rendered = _services.Renderer.Render(map, IMapSchema.MapBudget);
        rendered.Text.ShouldContain("net8.0");
        rendered.Text.ShouldContain("netstandard2.0");
        rendered.Text.ShouldContain("T:Sample.Core.Order");
        rendered.Text.ShouldContain("T:Sample.Core.Legacy");
    }

    [Fact]
    public void ShouldPublishEveryFrameworkOfAProject()
    {
        using var repo = new TempRepo();
        var net8 = Write(repo, "net8.0", "T:Sample.Core.Order");
        var netStandard = Write(repo, "netstandard2.0", "T:Sample.Core.Legacy");

        var map = _services.Aggregator.Aggregate(new[] { net8, netStandard }, "rev");
        var manifest = _services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);

        // One snapshot entry and one symbols file per framework: a reader who opens the map of one
        // framework must not be shown the declarations of another.
        manifest.Projects.Length.ShouldBe(2);
        manifest.Projects[0].Framework.ShouldBe("net8.0");
        manifest.Projects[1].Framework.ShouldBe("netstandard2.0");
        manifest.SymbolFiles.Length.ShouldBe(2);
        manifest.SymbolFiles[0].ShouldNotBe(manifest.SymbolFiles[1]);

        foreach (var file in manifest.SymbolFiles)
        {
            File.Exists(repo.PathOf(IMapSchema.SnapshotDirectory + "/" + file)).ShouldBeTrue();
        }

        var net8Symbols = File.ReadAllText(repo.PathOf(IMapSchema.SnapshotDirectory + "/" + manifest.SymbolFiles[0]));
        var netStandardSymbols = File.ReadAllText(repo.PathOf(IMapSchema.SnapshotDirectory + "/" + manifest.SymbolFiles[1]));
        net8Symbols.ShouldContain("T:Sample.Core.Order");
        net8Symbols.ShouldNotContain("T:Sample.Core.Legacy");
        netStandardSymbols.ShouldContain("T:Sample.Core.Legacy");
    }

    /// <summary>
    /// The frameworks of one project export almost the same types, so the listing names the project
    /// once and marks a type that only some frameworks compile. A list per framework spent the budget
    /// of the map once per framework and left five types of a library in the map of a real solution.
    /// </summary>
    [Fact]
    public void ShouldListAProjectOnceForAllItsFrameworks()
    {
        using var repo = new TempRepo();
        var net8 = Write(repo, "net8.0", "T:Sample.Core.Order");
        var netStandard = Write(repo, "netstandard2.0", "T:Sample.Core.Legacy");
        net8.Symbols.Add(Shared(repo, "T:Sample.Core.Shared"));
        netStandard.Symbols.Add(Shared(repo, "T:Sample.Core.Shared"));

        var map = _services.Aggregator.Aggregate(new[] { net8, netStandard }, "rev");
        var rendered = _services.Renderer.Render(map, IMapSchema.MapBudget);

        var headings = 0;
        foreach (var line in rendered.Text.Split('\n'))
        {
            if (line.StartsWith("### Sample.Core", StringComparison.Ordinal))
            {
                headings++;
            }
        }

        headings.ShouldBe(1);
        rendered.Text.ShouldContain("net8.0, netstandard2.0");
        rendered.Text.ShouldContain("T:Sample.Core.Order");
        rendered.Text.ShouldContain("T:Sample.Core.Legacy");

        // A type both frameworks compile is not marked, and one that only some of them compile is.
        rendered.Text.ShouldContain("TFM: net8.0");
        rendered.Text.ShouldContain("TFM: netstandard2.0");
    }

    private static SymbolEntry Shared(TempRepo repo, string id)
    {
        var name = id.Substring(id.LastIndexOf(".", System.StringComparison.Ordinal) + 1);
        return new SymbolEntry
        {
            Id = id,
            Name = name,
            Namespace = "Sample.Core",
            Kind = "class",
            Signature = "public class " + name,
            Accessibility = "public",
            File = "src/Shared.cs",
            Span = "1:1-2:2",
            Project = "Sample.Core",
            Documentation = "Shared by every framework."
        };
    }

    /// <summary>
    /// Writes the map of one framework of a project and returns what a publish reads back, so the
    /// test exercises the disk layout the build produces and not an object built by hand.
    /// </summary>
    private IndexResult Write(TempRepo repo, string framework, string id)
    {
        var project = new IndexResult
        {
            Project = "Sample.Core",
            ProjectPath = "src/Sample.Core.csproj",
            Framework = framework,
            Role = IMapRoles.Source,
            Fingerprint = framework
        };

        var name = id.Substring(id.LastIndexOf(".", System.StringComparison.Ordinal) + 1);
        project.Symbols.Add(new SymbolEntry
        {
            Id = id,
            Name = name,
            Namespace = "Sample.Core",
            Kind = "class",
            Signature = "public class " + name,
            Accessibility = "public",
            File = "src/Order.cs",
            Span = "1:1-2:2",
            Project = "Sample.Core"
        });

        var directory = _services.MapWriter.WorkDirectory(repo.Root, "Sample.Core", framework);
        _services.MapWriter.Write(directory, project, "1.0.0");
        return _services.MapWriter.Read(directory);
    }
}
