using System.Collections.Generic;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// Renders a solution map that a test builds by hand. The renderer is the only object under test, so a
/// failure points at the listing and at nothing else: no compilation, no build and no file is involved.
/// </summary>
public class MapRendererTests
{
    private readonly TestServices _services = new TestServices();

    /// <summary>
    /// A solution is not ordered by size, and the map lists its projects in the ordinal order of their
    /// names. Cutting the rendered text at the budget therefore drops every project after the first big
    /// one, and a reader of a real map saw a hundred benchmark types and no library at all.
    /// </summary>
    [Fact]
    public void ShouldNameEveryProjectEvenWhenTheListingIsCut()
    {
        var map = Map(Project("Alpha", 200), Project("Beta", 2), Project("Zeta", 1));

        var rendered = _services.Renderer.Render(map, 4000);

        rendered.Truncated.ShouldBeTrue();
        rendered.Text.ShouldContain("### Alpha");
        rendered.Text.ShouldContain("### Beta");
        rendered.Text.ShouldContain("### Zeta");
        rendered.Text.ShouldContain("T:Zeta.Small");
        rendered.Text.Length.ShouldBeLessThanOrEqualTo(4000);
    }

    [Fact]
    public void ShouldNameEveryTypeWhenTheListingFits()
    {
        var map = Map(Project("Alpha", 3), Project("Beta", 2));

        var rendered = _services.Renderer.Render(map, IMapSchema.MapBudget);

        rendered.Truncated.ShouldBeFalse();
        rendered.Entries.ShouldBe(5);
        rendered.Text.ShouldContain("T:Alpha.Type0");
        rendered.Text.ShouldContain("T:Beta.Type1");
    }

    /// <summary>A project of a solution with the given number of exported types, one per file.</summary>
    private static IndexResult Project(string name, int types)
    {
        var project = new IndexResult { Project = name, ProjectPath = "src/" + name + "/" + name + ".csproj", Role = IMapRoles.Source };
        for (var i = 0; i < types; i++)
        {
            project.Symbols.Add(new SymbolEntry
            {
                Id = "T:" + name + ".Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Name = "Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Namespace = name,
                Kind = "class",
                Signature = "public class Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Accessibility = "public",
                File = "src/" + name + "/Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".cs",
                Span = "1:1-2:2",
                Project = name
            });
        }

        if (types == 1)
        {
            // A single type has a name a reader recognises, so a cut listing is checked by that name.
            project.Symbols[0].Id = "T:" + name + ".Small";
            project.Symbols[0].Name = "Small";
            project.Symbols[0].Signature = "public class Small";
        }

        return project;
    }

    private static SolutionMap Map(params IndexResult[] projects)
    {
        var map = new SolutionMap { Revision = "local" };
        foreach (var project in projects)
        {
            map.Projects.Add(project);
            foreach (var symbol in project.Symbols)
            {
                map.Symbols.Add(new SolutionSymbol(
                    symbol.Id,
                    symbol.Project,
                    symbol.File,
                    symbol.Signature,
                    symbol.Kind,
                    symbol.Span,
                    symbol.Documentation,
                    new[] { symbol.Project },
                    symbol.UsedBy));
            }
        }

        return map;
    }
}
