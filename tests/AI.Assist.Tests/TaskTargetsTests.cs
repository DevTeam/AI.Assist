using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace AI.Assist.Tests;

/// <summary>
/// Checks the contract between the targets file and the task it calls. A consumer of the package never
/// edits this file, so a mistake in it is a mistake every project pays for: a build that fails over a
/// property nobody was asked to set, or a task parameter that no longer exists.
/// </summary>
public class TaskTargetsTests
{
    private static readonly string TargetsPath = Path.Combine(
        RepositoryRoot(),
        "src",
        "AI.Assist.Tasks",
        "build",
        "AI.Assist.targets");

    [Fact]
    public void ShouldNotMakeAPathRelativeInsideTheBuild()
    {
        var targets = Read();

        // An MSBuild function call over an empty property fails the target with MSB4184, and a map may
        // never break a build. The path is computed in the task, where a missing value falls back.
        var calls = targets.Descendants()
            .Attributes()
            .Select(attribute => attribute.Value)
            .Where(value => value.Contains("MakeRelative", StringComparison.Ordinal))
            .ToList();

        calls.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldGiveTheRepositoryRootADefaultInsteadOfLeavingItEmpty()
    {
        var targets = Read();
        var root = targets.Descendants("AI_AssistRepositoryRoot").Single();

        root.Attribute("Condition").ShouldNotBeNull();
        root.Value.ShouldBe("$(MSBuildProjectDirectory)");
    }

    [Fact]
    public void ShouldPassThePathTheTaskDeclares()
    {
        var targets = Read();
        var task = targets.Descendants("IndexTask").Single();

        // The task reads ProjectFullPath and computes the relative form itself; a parameter it does not
        // declare would fail the build of every consumer.
        task.Attribute("ProjectFullPath").ShouldNotBeNull();
        task.Attribute("ProjectPath").ShouldBeNull();
        task.Attribute("ProjectFullPath")!.Value.ShouldBe("$(MSBuildProjectFullPath)");
    }

    private static XDocument Read() => XDocument.Load(TargetsPath);

    /// <summary>The directory of the repository, found from the test output directory.</summary>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AI.Assist.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory == null)
        {
            throw new InvalidOperationException("The repository root was not found from " + AppContext.BaseDirectory + ".");
        }

        return directory.FullName;
    }
}
