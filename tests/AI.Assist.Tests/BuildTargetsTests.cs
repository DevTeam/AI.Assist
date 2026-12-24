using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace AI.Assist.Tests;

/// <summary>
/// Checks that the steps of the console build name the packages of the tool the way a feed and a
/// consumer do. The local tool step passed the command name <c>ai-assist</c> to
/// <c>dotnet tool update</c>, and a feed resolves a package id: the step failed on every run while
/// the README listed it as a working command.
/// </summary>
public class BuildTargetsTests
{
    private readonly RepositoryLocations _locations = new();

    private string Root => _locations.Root;

    [Fact]
    public void ShouldInstallTheLocalToolByItsPackageId()
    {
        var project = File.ReadAllText(Path.Combine(Root, "src", "AI.Assist.Cli", "AI.Assist.Cli.csproj"));
        var packageId = Resolve(Value(project, "PackageId"));
        var commandName = Value(project, "ToolCommandName");
        var source = File.ReadAllText(Path.Combine(Root, "build", "Core", "Targets", "BuildTargets.cs"));

        // The two names differ on purpose: the package is installed by its id, the command it gives
        // a user is the shorter one. A test that only checked one of them would not see a mix-up.
        packageId.ShouldBe("AI.Assist.Cli");
        commandName.ShouldBe("ai-assist");
        Value(project, "PackAsTool").ToLowerInvariant().ShouldBe("true");

        var match = Regex.Match(source, "\"update\",\\s*\"(?<name>[^\"]+)\"");
        match.Success.ShouldBeTrue("The tool step of the build no longer calls dotnet tool update with a package argument.");
        var name = match.Groups["name"].Value;

        name.ShouldBe(packageId);
        name.ShouldNotBe(commandName);
    }

    /// <summary>
    /// <c>build index</c> used to build the solution alone, and a solution project imported no map targets,
    /// so <c>publish</c> found only the maps of the samples and wrote a snapshot that did not describe
    /// the tool. The step now builds the solution twice: a normal build, then an incremental build with
    /// the private opt-in property that imports the targets for the projects of the solution.
    /// </summary>
    [Fact]
    public void ShouldMapTheSolutionItselfInASecondBuildOfTheIndexStep()
    {
        var source = File.ReadAllText(Path.Combine(Root, "build", "Core", "Targets", "SampleTargets.cs"));
        var index = source.Substring(source.IndexOf("class IndexTarget", StringComparison.Ordinal));

        Regex.Matches(index, "-p:_AI_AssistSelfMap=true").Count.ShouldBe(1);

        var targets = Path.Combine(Root, "Directory.Build.targets");
        File.Exists(targets).ShouldBeTrue(
            "The solution has no root Directory.Build.targets that imports the map targets for the self-map build.");
        var text = File.ReadAllText(targets);
        text.ShouldContain("src/AI.Assist.Tasks/build/AI.Assist.targets");
        text.ShouldContain("_AI_AssistSelfMap");

        // The samples carry the package or import the targets themselves, and they are consumers of the
        // tool rather than its sources.
        text.ShouldContain("samples");
    }

    /// <summary>
    /// The second build of <c>build index</c> runs while MSBuild holds the task assembly from the first
    /// one. The targets therefore keep every compiler input identical to the normal build during the
    /// self map: no analyzer and no compiler-visible property, or every project would be recompiled and
    /// the task project would try to overwrite the very assembly that is loaded.
    /// </summary>
    [Fact]
    public void ShouldKeepTheCompilerInputsOfTheSelfMapBuildIdenticalToANormalBuild()
    {
        var targets = XDocument.Load(Path.Combine(
            Root, "src", "AI.Assist.Tasks", "build", "AI.Assist.targets"));

        var analyzerGroups = targets.Descendants("ItemGroup")
            .Where(group => group.Elements("Analyzer").Any())
            .ToList();
        analyzerGroups.ShouldNotBeEmpty();
        foreach (var group in analyzerGroups)
        {
            (group.Attribute("Condition")?.Value ?? string.Empty).ShouldContain("_AI_AssistSelfMap");
        }

        var propertyGroups = targets.Descendants("ItemGroup")
            .Where(group => group.Elements("CompilerVisibleProperty").Any())
            .ToList();
        propertyGroups.ShouldNotBeEmpty();
        foreach (var group in propertyGroups)
        {
            (group.Attribute("Condition")?.Value ?? string.Empty).ShouldContain("_AI_AssistSelfMap");
        }

        var prepare = targets.Descendants("Target")
            .Single(element => element.Attribute("Name")?.Value == "AI_AssistPrepareGeneratorProperties");
        (prepare.Attribute("Condition")?.Value ?? string.Empty).ShouldContain("_AI_AssistSelfMap");
    }

    /// <summary>
    /// The tool step installs the command line into a directory of the repository, and the README lists
    /// the step among the build commands. That directory was not ignored: the first run of the step left
    /// the whole extracted package as untracked files of the work tree.
    /// </summary>
    [Fact]
    public void ShouldIgnoreTheToolDirectoryTheToolStepInstallsInto()
    {
        var source = File.ReadAllText(Path.Combine(Root, "build", "Core", "Targets", "BuildTargets.cs"));
        var match = Regex.Match(source, "\"--tool-path\",\\s*Path\\.Combine\\(root,\\s*\"(?<name>[^\"]+)\"\\)");
        match.Success.ShouldBeTrue("The tool step of the build no longer names a tool directory next to the solution.");
        var directory = match.Groups["name"].Value;

        var ignore = File.ReadAllLines(Path.Combine(Root, ".gitignore"));
        ignore.ShouldContain(line => line.Trim() == directory + "/" || line.Trim() == directory,
            "The tool directory '" + directory + "' that `build tool` writes is not ignored by git.");
    }

    /// <summary>
    /// <c>verify</c> checks that the committed snapshot matches the sources without writing it, so it
    /// reads the work directories of the last build and hands their freshness to the command line. The
    /// step used to exist only as a tool command, and CI never ran it: the snapshot of the repository
    /// was stale while every check was green.
    /// </summary>
    [Fact]
    public void ShouldVerifyTheSnapshotInItsOwnBuildStep()
    {
        var source = File.ReadAllText(Path.Combine(Root, "build", "Core", "Targets", "SampleTargets.cs"));
        var start = source.IndexOf("class VerifyTarget", StringComparison.Ordinal);
        start.ShouldBeGreaterThan(-1, "The build registers no verify step.");
        var end = source.IndexOf("class IndexTarget", start, StringComparison.Ordinal);
        end.ShouldBeGreaterThan(start, "The verify step is not a target of its own.");
        var verify = source.Substring(start, end - start);

        verify.ShouldContain("\"verify\"");
        verify.ShouldContain("\"-p:_AI_AssistSelfMap=true\"");
        verify.ShouldContain("\"--\", \"verify\", \"--root\", root");
        verify.ShouldContain("settings.ToolFramework");
        verify.ShouldContain("verify.ExitCode");
        verify.ShouldNotContain("\"publish\"");

        var root = File.ReadAllText(Path.Combine(Root, "build", "Core", "Targets", "RootTarget.cs"));
        root.ShouldContain("VerifyTarget verify");
        root.ShouldContain("verify,");

        var readme = File.ReadAllText(Path.Combine(Root, "README.md"));
        readme.ShouldContain("dotnet run --project ./build -- verify");

        var template = File.ReadAllText(Path.Combine(Root, "readme", "BuildAndPackagesTemplate.md"));
        template.ShouldContain("check-windows");
        template.ShouldContain("`verify`");
    }

    private static string Value(string project, string name)
    {
        var match = Regex.Match(project, "<" + name + ">(?<value>[^<]*)</" + name + ">");
        match.Success.ShouldBeTrue("The project declares no " + name + ".");
        return match.Groups["value"].Value.Trim();
    }

    /// <summary>Substitutes the properties of the repository the project refers to, as MSBuild does.</summary>
    private string Resolve(string value)
    {
        var props = File.ReadAllText(Path.Combine(Root, "Directory.Build.props"));
        var result = value;
        for (var pass = 0; pass < 8; pass++)
        {
            var match = Regex.Match(result, @"\$\((?<name>[A-Za-z_][A-Za-z0-9_]*)\)");
            if (!match.Success)
            {
                break;
            }

            var name = match.Groups["name"].Value;
            var declared = Regex.Match(props, "<" + name + "(?:\\s[^>]*)?>(?<value>[^<]*)</" + name + ">");
            if (!declared.Success)
            {
                break;
            }

            result = result.Replace(match.Value, declared.Groups["value"].Value.Trim(), StringComparison.Ordinal);
        }

        return result;
    }
}
