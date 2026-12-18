using System;
using System.IO;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// The size a snapshot reports about its own Markdown. A number that a reader compares with bytes of a
/// file is worth what its unit says, and this map is full of <c>—</c> and <c>·</c>.
/// </summary>
public class SnapshotManifestTests
{
    private readonly TestServices _services = new TestServices();

    /// <summary>
    /// <c>mapChars</c> was measured against the bytes of the file and disagreed by exactly the characters
    /// that take more than one byte in UTF-8, so a reader could not tell a truncated map from a
    /// miscounted one. The number is characters of the rendered Markdown, and this test keeps it so.
    /// </summary>
    [Fact]
    public void ShouldCountTheCharactersOfTheRenderedMap()
    {
        using var repo = new TempRepo();
        var project = new IndexResult { Project = "Типы", ProjectPath = "src/Tipy/Tipy.csproj", Role = IMapRoles.Source };
        project.Symbols.Add(new SymbolEntry
        {
            Id = "T:Типы.Тип",
            Name = "Тип",
            Namespace = "Типы",
            Kind = "class",
            Signature = "public class Тип",
            Accessibility = "public",
            File = "src/Tipy/Тип.cs",
            Span = "1:1-2:2",
            Project = "Типы"
        });

        var map = _services.Aggregator.Aggregate(new[] { project }, "rev");
        var manifest = _services.SnapshotWriter.Write(repo.Root, map, "1.0.0", IMapSchema.MapBudget);

        var text = File.ReadAllText(repo.PathOf(".ai/" + IMapSchema.MapFileName));

        // The map is really made of characters that take more than one byte, or the test proves nothing.
        text.ShouldContain("Тип");
        var bytes = new FileInfo(repo.PathOf(".ai/" + IMapSchema.MapFileName)).Length;
        bytes.ShouldBeGreaterThan(text.Length);

        manifest.MapChars.ShouldBe(text.Length);
        manifest.MapChars.ShouldBeLessThan(Convert.ToInt32(bytes));
    }
}
