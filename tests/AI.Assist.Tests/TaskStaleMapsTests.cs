using System.Diagnostics;
using System.Text;

namespace AI.Assist.Tests;

/// <summary>
/// A project that changes between one framework and several writes its map in another layout:
/// <c>obj/ai/&lt;Project&gt;</c> or <c>obj/ai/&lt;Project&gt;/&lt;framework&gt;</c>. The map of the
/// other layout must not stay on disk, or a reader of the work directories — <c>publish</c> among
/// them — reports the same project twice with declarations that no current build produced. The test
/// drives a real <c>dotnet build</c>, because the cleanup belongs to the task that build runs.
/// </summary>
public class TaskStaleMapsTests
{
    private readonly RepositoryLocations _locations = new();

    [Fact]
    public void ShouldRemoveTheNestedMapOfAnotherFrameworkLayout()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "App", "<TargetFramework>net11.0</TargetFramework>");
        var stale = Path.Combine(project, "obj", "ai", "App", "net11.0");
        WriteMap(stale);

        Build(project);

        var fresh = Path.Combine(project, "obj", "ai", "App");
        File.Exists(Path.Combine(fresh, "manifest.json")).ShouldBeTrue();
        File.Exists(Path.Combine(fresh, "symbols.ndjson")).ShouldBeTrue();
        File.Exists(Path.Combine(stale, "manifest.json")).ShouldBeFalse();
        File.Exists(Path.Combine(stale, "symbols.ndjson")).ShouldBeFalse();
        File.Exists(Path.Combine(stale, "files.ndjson")).ShouldBeFalse();
        File.Exists(Path.Combine(stale, "di.ndjson")).ShouldBeFalse();
        Directory.Exists(stale).ShouldBeFalse();
    }

    [Fact]
    public void ShouldRemoveTheFlatMapOfAnotherFrameworkLayout()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "Multi", "<TargetFrameworks>net11.0</TargetFrameworks>");
        var flat = Path.Combine(project, "obj", "ai", "Multi");
        WriteMap(flat);

        Build(project);

        var fresh = Path.Combine(flat, "net11.0");
        File.Exists(Path.Combine(fresh, "manifest.json")).ShouldBeTrue();
        File.Exists(Path.Combine(fresh, "symbols.ndjson")).ShouldBeTrue();
        File.Exists(Path.Combine(flat, "manifest.json")).ShouldBeFalse();
        File.Exists(Path.Combine(flat, "symbols.ndjson")).ShouldBeFalse();
        File.Exists(Path.Combine(flat, "files.ndjson")).ShouldBeFalse();
        File.Exists(Path.Combine(flat, "di.ndjson")).ShouldBeFalse();
    }

    [Fact]
    public void ShouldKeepAFileThatIsNotPartOfTheMap()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "Kept", "<TargetFramework>net11.0</TargetFramework>");
        var stale = Path.Combine(project, "obj", "ai", "Kept", "net11.0");
        WriteMap(stale);
        File.WriteAllText(Path.Combine(stale, "notes.txt"), "mine");

        Build(project);

        File.Exists(Path.Combine(stale, "manifest.json")).ShouldBeFalse();
        File.Exists(Path.Combine(stale, "notes.txt")).ShouldBeTrue();
    }

    /// <summary>A map of a build of the other framework layout, as it would be left on disk.</summary>
    private static void WriteMap(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "manifest.json"), "{}");
        File.WriteAllText(Path.Combine(directory, "symbols.ndjson"), string.Empty);
        File.WriteAllText(Path.Combine(directory, "files.ndjson"), string.Empty);
        File.WriteAllText(Path.Combine(directory, "di.ndjson"), string.Empty);
    }

    /// <summary>
    /// Creates a project that imports the targets of this repository and uses the task assembly this
    /// repository built, so the test exercises the code it is written next to and needs no package feed.
    /// </summary>
    private string WriteProject(TempRepo repo, string name, string frameworks)
    {
        var root = _locations.Root;
        var directory = Path.Combine(repo.Root, name);
        Directory.CreateDirectory(directory);

        var configuration = Configuration(root);
        var tasks = Path.Combine(root, "src", "AI.Assist.Tasks", "bin", configuration, "netstandard2.0", "AI.Assist.Tasks.dll");
        if (!File.Exists(tasks))
        {
            tasks = Path.Combine(root, "src", "AI.Assist.Tasks", "bin", "Release", "netstandard2.0", "AI.Assist.Tasks.dll");
        }

        var targets = Path.Combine(root, "src", "AI.Assist.Tasks", "build", "AI.Assist.targets");
        var project = new StringBuilder();
        project.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        project.AppendLine("  <PropertyGroup>");
        project.AppendLine("    " + frameworks);
        project.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        project.AppendLine("    <Nullable>enable</Nullable>");
        project.AppendLine("    <AI_AssistRepositoryRoot>$(MSBuildThisFileDirectory)..\\</AI_AssistRepositoryRoot>");
        project.AppendLine("    <AI_AssistTasksAssembly>" + tasks + "</AI_AssistTasksAssembly>");
        project.AppendLine("    <AI_AssistGeneratorVersion>1.0.0</AI_AssistGeneratorVersion>");
        project.AppendLine("    <AI_AssistRevision>local</AI_AssistRevision>");
        project.AppendLine("  </PropertyGroup>");
        project.AppendLine("  <Import Project=\"" + targets + "\" />");
        project.AppendLine("</Project>");

        var projectPath = Path.Combine(directory, name + ".csproj");
        File.WriteAllText(projectPath, project.ToString());
        File.WriteAllText(Path.Combine(directory, "Order.cs"), "namespace " + name + ";\n\npublic class Order\n{\n    public int Total => 1;\n}\n");
        return directory;
    }

    /// <summary>The configuration the test assembly itself was built with.</summary>
    private static string Configuration(string root)
    {
        var relative = Path.GetRelativePath(root, AppContext.BaseDirectory).Replace('\\', '/');
        var parts = relative.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        var index = Array.IndexOf(parts, "bin");
        return index >= 0 && index + 1 < parts.Length ? parts[index + 1] : "Release";
    }

    private static void Build(string projectDirectory)
    {
        var project = Directory.GetFiles(projectDirectory, "*.csproj");
        project.Length.ShouldBe(1);
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = projectDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // The build loads the task assembly from this repository's bin directory. A reused MSBuild
        // node keeps that assembly loaded after the build, and the next build of the solution then
        // cannot overwrite it.
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        foreach (var argument in new[] { "build", Path.GetFileName(project[0]), "-c", "Release", "-v", "minimal", "--nologo" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(120000).ShouldBeTrue();
        process.ExitCode.ShouldBe(0, output + error);
    }
}
