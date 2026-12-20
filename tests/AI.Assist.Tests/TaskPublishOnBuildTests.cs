using System.Diagnostics;
using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

/// <summary>
/// <c>AI_AssistPublishOnBuild</c> refreshes <c>.ai/</c> after a build. In a consumer of the package the
/// source generator writes <c>obj/ai/</c> during <c>CoreCompile</c>, before the task runs, so the task
/// reports the map as up to date; the snapshot still has to be published, and a build that changed
/// nothing must not move a file or a modification time of the snapshot. The tests drive a real
/// <c>dotnet build</c>, because the condition that skipped the publish target belonged to MSBuild.
/// </summary>
public class TaskPublishOnBuildTests
{
    private readonly RepositoryLocations _locations = new();

    [Fact]
    public void ShouldPublishTheSnapshotWhenTheGeneratorAlreadyWroteTheMap()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "App", publishOnBuild: true);

        Build(project);

        // The generator wrote the map during the compilation; the task found it up to date.
        File.Exists(Path.Combine(project, "obj", "ai", "App", "manifest.json")).ShouldBeTrue();

        var snapshot = Path.Combine(repo.Root, IMapSchema.SnapshotDirectory);
        File.Exists(Path.Combine(snapshot, IMapSchema.MapFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(snapshot, IMapSchema.SolutionManifestFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(snapshot, IMapSchema.FilesFileName)).ShouldBeTrue();
        File.Exists(Path.Combine(snapshot, "symbols", "App.ndjson")).ShouldBeTrue();
        File.Exists(Path.Combine(snapshot, IMapSchema.BlockFileName)).ShouldBeTrue();

        File.ReadAllText(Path.Combine(snapshot, IMapSchema.MapFileName)).ShouldContain("App");
        var manifest = File.ReadAllText(Path.Combine(snapshot, IMapSchema.SolutionManifestFileName));
        manifest.ShouldContain("\"project\":\"App\"");
        manifest.ShouldContain("\"symbolFiles\":[\"symbols/App.ndjson\"]");
        File.ReadAllText(Path.Combine(snapshot, IMapSchema.BlockFileName)).Trim().Length.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void ShouldLeaveTheSnapshotUntouchedWhenASecondBuildChangesNothing()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "App", publishOnBuild: true);

        Build(project);
        var snapshot = Path.Combine(repo.Root, IMapSchema.SnapshotDirectory);
        Directory.Exists(snapshot).ShouldBeTrue();
        var before = SnapshotFiles(snapshot);

        // A file system gives a write a new modification time; a pause makes a rewrite visible.
        Thread.Sleep(1200);
        Build(project);

        var after = SnapshotFiles(snapshot);
        after.Keys.ShouldBe(before.Keys);
        foreach (var pair in before)
        {
            after[pair.Key].Bytes.ShouldBe(pair.Value.Bytes, pair.Key);
            after[pair.Key].LastWriteTimeUtc.ShouldBe(pair.Value.LastWriteTimeUtc, pair.Key);
        }
    }

    [Fact]
    public void ShouldNotPublishTheSnapshotWhenPublishOnBuildIsNotSet()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "App", publishOnBuild: false);

        Build(project);

        File.Exists(Path.Combine(project, "obj", "ai", "App", "manifest.json")).ShouldBeTrue();
        Directory.Exists(Path.Combine(repo.Root, IMapSchema.SnapshotDirectory)).ShouldBeFalse();
    }

    private static Dictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)> SnapshotFiles(string snapshot)
    {
        var result = new Dictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)>(StringComparer.Ordinal);
        var paths = Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories);
        Array.Sort(paths, StringComparer.Ordinal);
        foreach (var path in paths)
        {
            result[Path.GetRelativePath(snapshot, path).Replace('\\', '/')] =
                (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        }

        return result;
    }

    /// <summary>
    /// Creates a project that imports the targets of this repository and uses the task and the
    /// generator this repository built: the generator writes the map during the compilation the way
    /// the package does for a consumer, so the task meets an up-to-date map on the first build.
    /// </summary>
    private string WriteProject(TempRepo repo, string name, bool publishOnBuild)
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

        var generator = Path.Combine(root, "src", "AI.Assist.Generator", "bin", configuration, "netstandard2.0", "AI.Assist.Generator.dll");
        if (!File.Exists(generator))
        {
            generator = Path.Combine(root, "src", "AI.Assist.Generator", "bin", "Release", "netstandard2.0", "AI.Assist.Generator.dll");
        }

        var targets = Path.Combine(root, "src", "AI.Assist.Tasks", "build", "AI.Assist.targets");
        var project = new StringBuilder();
        project.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        project.AppendLine("  <PropertyGroup>");
        project.AppendLine("    <TargetFramework>net11.0</TargetFramework>");
        project.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        project.AppendLine("    <Nullable>enable</Nullable>");
        project.AppendLine("    <AI_AssistRepositoryRoot>$(MSBuildThisFileDirectory)..\\</AI_AssistRepositoryRoot>");
        project.AppendLine("    <AI_AssistRepositoryLayout>true</AI_AssistRepositoryLayout>");
        project.AppendLine("    <AI_AssistTasksAssembly>" + tasks + "</AI_AssistTasksAssembly>");
        project.AppendLine("    <AI_AssistGeneratorAssembly>" + generator + "</AI_AssistGeneratorAssembly>");
        project.AppendLine("    <AI_AssistGeneratorVersion>1.0.0</AI_AssistGeneratorVersion>");
        project.AppendLine("    <AI_AssistRevision>local</AI_AssistRevision>");
        if (publishOnBuild)
        {
            project.AppendLine("    <AI_AssistPublishOnBuild>true</AI_AssistPublishOnBuild>");
        }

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
