using System.Diagnostics;
using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Tests;

/// <summary>
/// <c>ai-assist watch</c> keeps <c>obj/ai/</c> current with the same design-time build an IDE runs, and a
/// project built for several frameworks is a design-time build per framework. The command used to run
/// one build without a target framework: MSBuild answered MSB4057, nothing was written, and the watcher
/// still reported the project as up to date. The test drives the built tool, because the arguments and
/// the failure belong to MSBuild.
/// </summary>
public class WatcherTests
{
    private readonly RepositoryLocations _locations = new();

    [Fact]
    public void ShouldWriteTheMapOfEveryFrameworkOfAMultiTargetProject()
    {
        using var repo = new TempRepo();
        var project = WriteProject(repo, "App");
        Restore(project);

        var executable = Path.Combine(AppContext.BaseDirectory, "AI.Assist.Cli.exe");
        File.Exists(executable).ShouldBeTrue(executable);

        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = repo.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("watch");
        startInfo.ArgumentList.Add("--root");
        startInfo.ArgumentList.Add(repo.Root);

        using var process = Process.Start(startInfo)!;
        var standardOutput = new StringBuilder();
        var standardError = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                lock (standardOutput)
                {
                    standardOutput.AppendLine(e.Data);
                }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                lock (standardError)
                {
                    standardError.AppendLine(e.Data);
                }
            }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        var net10 = Path.Combine(project, "obj", "ai", "App", "net10.0", "manifest.json");
        var net11 = Path.Combine(project, "obj", "ai", "App", "net11.0", "manifest.json");
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (DateTime.UtcNow < deadline && (!File.Exists(net10) || !File.Exists(net11)))
            {
                Thread.Sleep(100);
            }

            File.Exists(net10).ShouldBeTrue("net10.0 map was not written. stdout: " + standardOutput + " stderr: " + standardError);
            File.Exists(net11).ShouldBeTrue("net11.0 map was not written. stdout: " + standardOutput + " stderr: " + standardError);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            process.WaitForExit(10000);
        }
    }

    private string WriteProject(TempRepo repo, string name)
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
        project.AppendLine("    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>");
        project.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        project.AppendLine("    <Nullable>enable</Nullable>");
        project.AppendLine("    <AI_AssistRepositoryRoot>$(MSBuildThisFileDirectory)..\\</AI_AssistRepositoryRoot>");
        project.AppendLine("    <AI_AssistRepositoryLayout>true</AI_AssistRepositoryLayout>");
        project.AppendLine("    <AI_AssistTasksAssembly>" + tasks + "</AI_AssistTasksAssembly>");
        project.AppendLine("    <AI_AssistGeneratorAssembly>" + generator + "</AI_AssistGeneratorAssembly>");
        project.AppendLine("    <AI_AssistGeneratorVersion>1.0.0</AI_AssistGeneratorVersion>");
        project.AppendLine("    <AI_AssistRevision>local</AI_AssistRevision>");
        project.AppendLine("  </PropertyGroup>");
        project.AppendLine("  <Import Project=\"" + targets + "\" />");
        project.AppendLine("</Project>");

        File.WriteAllText(Path.Combine(directory, name + ".csproj"), project.ToString());
        File.WriteAllText(Path.Combine(directory, "Order.cs"), "namespace " + name + ";\n\npublic class Order\n{\n    public int Total => 1;\n}\n");
        return directory;
    }

    private static string Configuration(string root)
    {
        var relative = Path.GetRelativePath(root, AppContext.BaseDirectory).Replace('\\', '/');
        var parts = relative.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        var index = Array.IndexOf(parts, "bin");
        return index >= 0 && index + 1 < parts.Length ? parts[index + 1] : "Release";
    }

    private static void Restore(string projectDirectory)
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
        startInfo.ArgumentList.Add("restore");
        startInfo.ArgumentList.Add(Path.GetFileName(project[0]));
        startInfo.ArgumentList.Add("--nologo");

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(120000).ShouldBeTrue();
        process.ExitCode.ShouldBe(0, output + error);
    }
}
