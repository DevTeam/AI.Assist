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

    /// <summary>
    /// A partial type is declared once per file, and the merge keeps one entry per id while the symbol
    /// files keep one line per declaration. A header that calls one number the other is a fact a reader
    /// counts on and finds wrong: a real map said 6598 declarations over 6804 lines.
    /// </summary>
    [Fact]
    public void ShouldNameBothTheDeclarationsAndTheSymbolRows()
    {
        var project = Project("Alpha", 2);
        var partial = Project("Alpha", 0);
        partial.Symbols.Add(new SymbolEntry
        {
            Id = "T:Alpha.Type0",
            Name = "Type0",
            Kind = "class",
            Signature = "public partial class Type0",
            Accessibility = "public",
            File = "src/Alpha/Type0.Other.cs",
            Span = "1:1-2:2",
            Project = "Alpha"
        });

        var map = _services.Aggregator.Aggregate(new[] { project, partial }, "local");
        map.Symbols.Count.ShouldBe(2);
        map.SymbolRows.ShouldBe(3);

        var rendered = _services.Renderer.Render(map, IMapSchema.MapBudget);

        rendered.Text.ShouldContain("Declarations: 2");
        rendered.Text.ShouldContain("Symbol rows: 3");
    }

    /// <summary>
    /// The share of documented declarations tells a reader how much of the map explains itself. On a real
    /// solution it was 7 %, and without that number a reader takes the missing comments for a defect of
    /// the map instead of a state of the sources.
    /// </summary>
    [Fact]
    public void ShouldNameTheDocumentedShare()
    {
        var project = Project("Alpha", 4);
        project.Symbols[0].Documentation = "The first type.";
        var map = Map(project);

        var rendered = _services.Renderer.Render(map, IMapSchema.MapBudget);

        rendered.Text.ShouldContain("Documented: 1 of 4");
    }

    /// <summary>
    /// A repository holds source files that no project of its solution compiles, and the map cannot
    /// list them. Without a line that says so, a reader takes the absence of a type for a defect of the
    /// code or of the map: a real repository had 178 such files and the map said nothing about them.
    /// </summary>
    [Fact]
    public void ShouldNameTheScopeOfTheMap()
    {
        var rendered = _services.Renderer.Render(Map(Project("Alpha", 2)), IMapSchema.MapBudget);

        rendered.Text.ShouldContain("Scope: only the projects of the solution");
        rendered.Text.ShouldContain("says nothing about whether it exists");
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

    private SolutionMap Map(params IndexResult[] projects)
    {
        // The aggregator builds the counts the header names, so the map of a test is the map a build
        // renders: a test that filled the fields by hand could agree with the renderer and not with the
        // snapshot.
        return _services.Aggregator.Aggregate(projects, "local");
    }
}
