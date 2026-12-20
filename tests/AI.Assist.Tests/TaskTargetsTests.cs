using System.Xml.Linq;

namespace AI.Assist.Tests;

/// <summary>
/// Checks the contract between the targets file and the task it calls. A consumer of the package never
/// edits this file, so a mistake in it is a mistake every project pays for: a build that fails over a
/// property nobody was asked to set, or a task parameter that no longer exists.
/// </summary>
public class TaskTargetsTests
{
    private readonly string _targetsPath = Path.Combine(
        new RepositoryLocations().Root,
        "src",
        "AI.Assist.Tasks",
        "build",
        "AI.Assist.targets");

    [Fact]
    public void ShouldNotMakeAPathRelativeInsideTheBuild()
    {
        var targets = XDocument.Load(_targetsPath);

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
        var targets = XDocument.Load(_targetsPath);
        var root = targets.Descendants("AI_AssistRepositoryRoot").Single();

        root.Attribute("Condition").ShouldNotBeNull();
        root.Value.ShouldBe("$(MSBuildProjectDirectory)");
    }

    /// <summary>
    /// The editorconfig the compiler reads is written by GenerateMSBuildEditorConfigFileCore, and
    /// GenerateMSBuildEditorConfigFile depends on it. Hooking only the outer target ran the
    /// preparation after the file was written, so the compiler received an empty
    /// AI_AssistConfigurationFiles and an empty AI_AssistProjectReferences for every project.
    /// </summary>
    [Fact]
    public void ShouldPrepareTheGeneratorPropertiesBeforeTheEditorConfigIsWritten()
    {
        var targets = XDocument.Load(_targetsPath);
        var target = targets.Descendants("Target")
            .Single(element => element.Attribute("Name")?.Value == "AI_AssistPrepareGeneratorProperties");
        var before = target.Attribute("BeforeTargets")?.Value ?? string.Empty;

        before.Split(';').Select(value => value.Trim()).ShouldContain("GenerateMSBuildEditorConfigFileCore");
    }

    /// <summary>
    /// The .NET SDK of an SDK-style project has no CompileDesignTime target, so naming it in
    /// AfterTargets produced an MSBuild warning on every build and described a design-time hook that
    /// never ran. CoreCompile is the target both a normal build and a design-time build run.
    /// </summary>
    [Fact]
    public void ShouldIndexAfterCoreCompileOnly()
    {
        var targets = XDocument.Load(_targetsPath);
        var target = targets.Descendants("Target")
            .Single(element => element.Attribute("Name")?.Value == "AI_AssistIndex");
        var after = target.Attribute("AfterTargets")?.Value ?? string.Empty;

        after.Split(';').Select(value => value.Trim()).ShouldBe(new[] { "CoreCompile" });
    }

    [Fact]
    public void ShouldPassThePathTheTaskDeclares()
    {
        var targets = XDocument.Load(_targetsPath);
        var task = targets.Descendants("IndexTask").Single();

        // The task reads ProjectFullPath and computes the relative form itself; a parameter it does not
        // declare would fail the build of every consumer.
        task.Attribute("ProjectFullPath").ShouldNotBeNull();
        task.Attribute("ProjectPath").ShouldBeNull();
        task.Attribute("ProjectFullPath")!.Value.ShouldBe("$(MSBuildProjectFullPath)");
    }

    /// <summary>
    /// The source generator of the package writes the map during CoreCompile, before AI_AssistIndex
    /// runs, so the task reports the map up to date on the first build of a consumer. A publish target
    /// that skipped an up-to-date map never refreshed .ai/ in a consumer of the package.
    /// </summary>
    [Fact]
    public void ShouldPublishTheSnapshotEvenWhenTheMapIsAlreadyUpToDate()
    {
        var targets = XDocument.Load(_targetsPath);
        var target = targets.Descendants("Target")
            .Single(element => element.Attribute("Name")?.Value == "AI_AssistPublishSnapshot");
        var condition = target.Attribute("Condition")?.Value ?? string.Empty;

        condition.ShouldContain("AI_AssistPublishOnBuild");
        condition.ShouldNotContain("AI_AssistUpToDate");
    }
}
