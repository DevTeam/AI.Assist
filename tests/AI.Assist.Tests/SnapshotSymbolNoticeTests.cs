using System.Text.RegularExpressions;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// A cut listing of <c>MAP.md</c> tells a reader where the rest of the declarations are, so the path it
/// names has to be a file <c>publish</c> actually wrote. A multi-targeted project publishes one symbol
/// file per framework (<c>&lt;Project&gt;.&lt;framework&gt;.ndjson</c>), and the notice used to point at
/// <c>&lt;Project&gt;.ndjson</c> — a file that does not exist for such a project.
/// </summary>
public class SnapshotSymbolNoticeTests
{
    private readonly TestServices _services = new TestServices();

    [Fact]
    public void ShouldNameTheSymbolFilesOfAMultiTargetProjectWhenItsListingIsCut()
    {
        using var repo = new TempRepo();
        var net8 = Project("net8.0");
        var netStandard = Project("netstandard2.0");
        var map = _services.Aggregator.Aggregate(new[] { net8, netStandard }, "rev");

        _services.SnapshotWriter.Write(repo.Root, map, "1.0.0", 4000);
        var text = repo.Read(".ai/MAP.md");

        text.ShouldContain("Listed within the budget");
        var named = SymbolFilesIn(text);
        named.ShouldContain("Sample.Core.net8.0.ndjson");
        named.ShouldContain("Sample.Core.netstandard2.0.ndjson");
        named.ShouldNotContain("Sample.Core.ndjson");
        foreach (var file in named)
        {
            File.Exists(repo.PathOf(".ai/symbols/" + file)).ShouldBeTrue(".ai/symbols/" + file);
        }
    }

    [Fact]
    public void ShouldNameTheSymbolFileOfASingleTargetProjectWhenItsListingIsCut()
    {
        using var repo = new TempRepo();
        var map = _services.Aggregator.Aggregate(new[] { Project(string.Empty) }, "rev");

        _services.SnapshotWriter.Write(repo.Root, map, "1.0.0", 4000);
        var text = repo.Read(".ai/MAP.md");

        text.ShouldContain("Listed within the budget");
        var named = SymbolFilesIn(text);
        named.ShouldContain("Sample.Core.ndjson");
        foreach (var file in named)
        {
            File.Exists(repo.PathOf(".ai/symbols/" + file)).ShouldBeTrue(".ai/symbols/" + file);
        }
    }

    /// <summary>The concrete symbol file names the rendered map mentions, placeholders excluded.</summary>
    private static List<string> SymbolFilesIn(string text)
    {
        var names = new List<string>();
        foreach (Match match in Regex.Matches(text, @"\.ai/symbols/(?<file>[A-Za-z0-9._-]+\.ndjson)"))
        {
            var name = match.Groups["file"].Value;
            if (!names.Contains(name, StringComparer.Ordinal))
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>A project with enough exported types for its listing to be cut at the budget of the map.</summary>
    private static IndexResult Project(string framework)
    {
        var project = new IndexResult
        {
            Project = "Sample.Core",
            ProjectPath = "src/Sample.Core.csproj",
            Framework = framework,
            Role = IMapRoles.Source,
            Fingerprint = framework.Length == 0 ? "single" : framework
        };

        for (var i = 0; i < 80; i++)
        {
            var suffix = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var name = "Type" + suffix;
            project.Symbols.Add(new SymbolEntry
            {
                Id = "T:Sample.Core." + name,
                Name = name,
                Namespace = "Sample.Core",
                Kind = "class",
                Signature = "public class " + name,
                Accessibility = "public",
                File = "src/" + name + ".cs",
                Span = "1:1-2:2",
                Project = "Sample.Core",
                Documentation = "A type of the sample that the listing cannot hold at this budget."
            });
        }

        return project;
    }
}
