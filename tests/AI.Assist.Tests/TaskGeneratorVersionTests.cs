using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

/// <summary>
/// A consumer of the package never sets <c>AI_AssistGeneratorVersion</c>: the README does not even
/// document the property, and the targets never fill it. The map a consumer gets therefore claimed
/// generator version <c>0.0.0</c>, whatever package wrote it, and the fingerprint check that rebuilds
/// a map of another generator version could never notice a package upgrade. The test imports the
/// targets exactly as the package does, without the property, and reads the manifest of a real build.
/// </summary>
public class TaskGeneratorVersionTests
{
    private readonly RepositoryLocations _locations = new();

    [Fact]
    public void ShouldStampTheVersionOfTheTaskAssemblyIntoTheMapOfAConsumer()
    {
        using var repo = new TempRepo();
        var root = _locations.Root;
        var configuration = Configuration(root);
        var tasks = Path.Combine(root, "src", "AI.Assist.Tasks", "bin", configuration, "netstandard2.0", "AI.Assist.Tasks.dll");
        if (!File.Exists(tasks))
        {
            tasks = Path.Combine(root, "src", "AI.Assist.Tasks", "bin", "Release", "netstandard2.0", "AI.Assist.Tasks.dll");
        }

        File.Exists(tasks).ShouldBeTrue("The task assembly of this repository must be built before this test: " + tasks);
        var expected = System.Reflection.AssemblyName.GetAssemblyName(tasks).Version!.ToString();
        expected.ShouldNotBe("0.0.0");

        var targets = Path.Combine(root, "src", "AI.Assist.Tasks", "build", "AI.Assist.targets");
        var directory = Path.Combine(repo.Root, "App");
        Directory.CreateDirectory(directory);
        var project = new StringBuilder();
        project.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        project.AppendLine("  <PropertyGroup>");
        project.AppendLine("    <TargetFramework>net11.0</TargetFramework>");
        project.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        project.AppendLine("    <Nullable>enable</Nullable>");
        project.AppendLine("    <AI_AssistRepositoryRoot>$(MSBuildThisFileDirectory)..\\</AI_AssistRepositoryRoot>");
        project.AppendLine("    <AI_AssistRepositoryLayout>true</AI_AssistRepositoryLayout>");
        project.AppendLine("    <AI_AssistTasksAssembly>" + tasks + "</AI_AssistTasksAssembly>");
        project.AppendLine("  </PropertyGroup>");
        project.AppendLine("  <Import Project=\"" + targets + "\" />");
        project.AppendLine("</Project>");
        File.WriteAllText(Path.Combine(directory, "App.csproj"), project.ToString());
        File.WriteAllText(Path.Combine(directory, "Order.cs"), "namespace App;\n\npublic class Order\n{\n    public int Total => 1;\n}\n");

        Build(directory);

        var manifestPath = Path.Combine(directory, "obj", "ai", "App", IMapSchema.ProjectManifestFileName);
        File.Exists(manifestPath).ShouldBeTrue();
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));

        // The generator is not loaded in this project: the task wrote the map, and the version still
        // has to name the writer, so an upgrade of the package rebuilds the map instead of trusting it.
        manifest.RootElement.GetProperty("generatorVersion").GetString().ShouldBe(expected);
    }

    /// <summary>
    /// A map written by another generator version is rebuilt instead of trusted. The manifest of a
    /// consumer build names the version of the package that wrote it, so a build that finds the
    /// version of another package rewrites the map with its own; without a version the targets never
    /// set, every consumer map said <c>0.0.0</c> and the check could not see a different package.
    /// </summary>
    [Fact]
    public void ShouldRebuildTheMapOfAConsumerWrittenByAnotherGeneratorVersion()
    {
        using var repo = new TempRepo();
        var root = _locations.Root;
        var configuration = Configuration(root);
        var tasks = Path.Combine(root, "src", "AI.Assist.Tasks", "bin", configuration, "netstandard2.0", "AI.Assist.Tasks.dll");
        if (!File.Exists(tasks))
        {
            tasks = Path.Combine(root, "src", "AI.Assist.Tasks", "bin", "Release", "netstandard2.0", "AI.Assist.Tasks.dll");
        }

        var targets = Path.Combine(root, "src", "AI.Assist.Tasks", "build", "AI.Assist.targets");
        var directory = Path.Combine(repo.Root, "App");
        Directory.CreateDirectory(directory);
        var project = new StringBuilder();
        project.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        project.AppendLine("  <PropertyGroup>");
        project.AppendLine("    <TargetFramework>net11.0</TargetFramework>");
        project.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        project.AppendLine("    <Nullable>enable</Nullable>");
        project.AppendLine("    <AI_AssistRepositoryRoot>$(MSBuildThisFileDirectory)..\\</AI_AssistRepositoryRoot>");
        project.AppendLine("    <AI_AssistRepositoryLayout>true</AI_AssistRepositoryLayout>");
        project.AppendLine("    <AI_AssistTasksAssembly>" + tasks + "</AI_AssistTasksAssembly>");
        project.AppendLine("  </PropertyGroup>");
        project.AppendLine("  <Import Project=\"" + targets + "\" />");
        project.AppendLine("</Project>");
        File.WriteAllText(Path.Combine(directory, "App.csproj"), project.ToString());
        File.WriteAllText(Path.Combine(directory, "Order.cs"), "namespace App;\n\npublic class Order\n{\n    public int Total => 1;\n}\n");

        Build(directory);
        var manifestPath = Path.Combine(directory, "obj", "ai", "App", IMapSchema.ProjectManifestFileName);
        File.Exists(manifestPath).ShouldBeTrue();

        // A map of another package: the same fingerprint, another writer. Nothing else is changed,
        // so only the version decides whether the map is trusted.
        var text = File.ReadAllText(manifestPath);
        var version = JsonDocument.Parse(text).RootElement.GetProperty("generatorVersion").GetString()!;
        File.WriteAllText(manifestPath, text.Replace("\"generatorVersion\":\"" + version + "\"", "\"generatorVersion\":\"9.9.9\"", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(directory, "obj", "ai", "App", IMapSchema.SymbolsFileName), string.Empty);

        Build(directory);

        using var rebuilt = JsonDocument.Parse(File.ReadAllText(manifestPath));
        rebuilt.RootElement.GetProperty("generatorVersion").GetString().ShouldBe(version);
        File.ReadAllLines(Path.Combine(directory, "obj", "ai", "App", IMapSchema.SymbolsFileName)).Length.ShouldBeGreaterThan(0);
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
