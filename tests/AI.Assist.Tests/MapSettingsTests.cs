using System.Collections.Generic;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// Reads the settings of a project the way the build passes them. A test holds the reader on its own,
/// so a wrong role points at the reader and not at a compilation: the role decides whether the map
/// lists the tests of a project and whether the file cards of it keep their reverse edges.
/// </summary>
public class MapSettingsTests
{
    private readonly TestServices _services = new TestServices();

    /// <summary>
    /// MSBuild never set the role property of this package, so every project reached the map as a
    /// source project: a test project published 1848 declarations as "src" and the map had no section
    /// for tests at all. The classifier of the repository already knows the rule, and it is the object
    /// the file cards use, so the reader asks it instead of inventing a rule of its own.
    /// </summary>
    [Fact]
    public void ShouldClassifyATestProjectWithoutTheRoleProperty()
    {
        var settings = _services.SettingsReader.TryRead(Properties(), PathOf("tests", "Sample.Tests", "Sample.Tests.csproj"));

        settings.ShouldNotBeNull();
        settings!.Role.ShouldBe(IMapRoles.Test);
    }

    [Fact]
    public void ShouldReadTheRolePropertyWhenTheBuildSetsIt()
    {
        var properties = Properties();
        properties["AI_AssistProjectRole"] = IMapRoles.Document;

        var settings = _services.SettingsReader.TryRead(properties, PathOf("src", "Sample.Core", "Sample.Core.csproj"));

        settings.ShouldNotBeNull();
        settings!.Role.ShouldBe(IMapRoles.Document);
    }

    [Fact]
    public void ShouldKeepASourceProjectAsSource()
    {
        var settings = _services.SettingsReader.TryRead(Properties(), PathOf("src", "Sample.Core", "Sample.Core.csproj"));

        settings.ShouldNotBeNull();
        settings!.Role.ShouldBe(IMapRoles.Source);
    }

    /// <summary>
    /// The task and the generator both receive an empty role from the targets, and both then ask the
    /// same rule. A test of the request is a test of the object both of them build.
    /// </summary>
    [Fact]
    public void ShouldResolveAnEmptyRoleWithTheClassifier()
    {
        var services = new TestServices();
        var request = new IndexRequest(services.Paths)
        {
            ProjectName = "Sample.Tests",
            ProjectPath = "tests/Sample.Tests/Sample.Tests.csproj",
            Role = string.Empty
        };

        request.ResolveRole(services.Roles).ShouldBe(IMapRoles.Test);

        var library = new IndexRequest(services.Paths)
        {
            ProjectName = "Sample.Core",
            ProjectPath = "src/Sample.Core/Sample.Core.csproj",
            Role = string.Empty
        };

        library.ResolveRole(services.Roles).ShouldBe(IMapRoles.Source);
    }

    [Fact]
    public void ShouldKeepARoleTheBuildSet()
    {
        var services = new TestServices();
        var request = new IndexRequest(services.Paths)
        {
            ProjectName = "Sample.Tests",
            ProjectPath = "tests/Sample.Tests/Sample.Tests.csproj",
            Role = IMapRoles.Document
        };

        request.ResolveRole(services.Roles).ShouldBe(IMapRoles.Document);
    }

    /// <summary>The properties MSBuild passes to a project of the repository.</summary>
    private static Dictionary<string, string> Properties()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ai-assist-settings");
        return new Dictionary<string, string>(System.StringComparer.Ordinal)
        {
            ["MSBuildProjectName"] = "Sample",
            ["AssemblyName"] = "Sample",
            ["AI_AssistRepositoryRoot"] = root.Replace('\\', '/'),
            ["AI_AssistWorkDirectory"] = root.Replace('\\', '/') + "/obj/ai/Sample"
        };
    }

    private static string PathOf(params string[] segments) =>
        System.IO.Path.Combine(new[] { System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ai-assist-settings") }.Concat(segments).ToArray());
}
