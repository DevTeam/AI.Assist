using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace AI.Assist.Mcp;

/// <summary>
/// Asks a build how one project is compiled. The answer comes from MSBuild itself, which is the only
/// authority on the sources, the references and the symbols a compiler is given: a reader that guessed
/// them from the project file would be a second, poorer evaluator of the project system.
/// </summary>
public interface IProjectQuery
{
    /// <summary>
    /// The compilation input of a project. A project built for several frameworks is asked for one of
    /// them; without a name the first one the project declares is used, because the outer build of a
    /// multi-targeted project compiles nothing.
    /// </summary>
    ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken);
}

/// <summary>The query of one project, run as a design-time build that compiles nothing.</summary>
public sealed class ProjectQuery : IProjectQuery
{
    /// <summary>
    /// The properties a compilation needs. They are named in one place, so the answer of the build and
    /// the reading of it cannot drift apart.
    /// </summary>
    private const string Properties =
        "AssemblyName,TargetFramework,TargetFrameworks,LangVersion,OutputType,DefineConstants,NoWarn,Nullable,"
        + "MSBuildProjectName,MSBuildProjectDirectory,BaseIntermediateOutputPath,IntermediateOutputPath";

    private readonly IMsBuild _msBuild;

    public ProjectQuery(IMsBuild msBuild)
    {
        _msBuild = msBuild;
    }

    public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken)
    {
        var first = Run(projectPath, null, cancellationToken);
        if (!first.Succeeded && first.Error.Length > 0)
        {
            return first;
        }

        // The outer build of a project that targets several frameworks has no source files of its own:
        // it names the frameworks and compiles each of them separately, so the first one is asked for.
        if (first.CompileFiles.Count == 0 && first.TargetFramework.Length == 0)
        {
            var framework = FirstFramework(projectPath, cancellationToken);
            if (framework.Length > 0)
            {
                return Run(projectPath, framework, cancellationToken);
            }
        }

        return first;
    }

    /// <summary>The first framework a multi-targeted project declares, or an empty string.</summary>
    private string FirstFramework(string projectPath, CancellationToken cancellationToken)
    {
        var values = _msBuild.Property(projectPath, "TargetFrameworks", cancellationToken);
        foreach (var part in values.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return string.Empty;
    }

    private ProjectQueryResult Run(string projectPath, string? framework, CancellationToken cancellationToken)
    {
        var result = new ProjectQueryResult
        {
            ProjectPath = Path.GetFullPath(projectPath)
        };

        // The answer is written to a file rather than read from the output of the process: a build
        // prints warnings, telemetry notices and the welcome message of the SDK, and a reader that
        // parsed the standard output would break the first time any of them appeared.
        var output = Path.Combine(Path.GetTempPath(), "ai-assist-query-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var arguments = Arguments(result.ProjectPath, framework, output);
            var exitCode = _msBuild.Run(arguments, Path.GetDirectoryName(result.ProjectPath)!, out var error, cancellationToken);
            if (exitCode != 0 || !File.Exists(output))
            {
                result.Error = "The build of " + Path.GetFileName(result.ProjectPath) + " answered "
                               + exitCode.ToString(CultureInfo.InvariantCulture) + ": " + First(error);
                return result;
            }

            Read(result, File.ReadAllText(output));
            return result;
        }
        catch (Exception exception) when (exception is IOException
                                          || exception is JsonException
                                          || exception is InvalidOperationException
                                          || exception is System.ComponentModel.Win32Exception)
        {
            result.Error = "The project could not be queried: " + exception.Message;
            return result;
        }
        finally
        {
            TryDelete(output);
        }
    }

    private static List<string> Arguments(string projectPath, string? framework, string output)
    {
        var arguments = new List<string>
        {
            "msbuild", projectPath,

            // The same target an IDE runs while a person edits: it resolves the references and the
            // sources of the project without producing an assembly, so a query never changes bin/.
            "-t:ResolveReferences",
            "-p:DesignTimeBuild=true",
            "-p:BuildingInsideVisualStudio=true",
            "-p:SkipCompilerExecution=true",
            "-p:ProvideCommandLineArgs=true",

            "-getProperty:" + Properties,
            "-getItem:Compile,ReferencePath",
            "-getResultOutputFile:" + output,
            "-v:quiet",
            "-nologo"
        };

        if (!string.IsNullOrEmpty(framework))
        {
            arguments.Add("-p:TargetFramework=" + framework);
        }

        return arguments;
    }

    private static void Read(ProjectQueryResult result, string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;

        if (root.TryGetProperty("Properties", out var properties))
        {
            result.AssemblyName = Value(properties, "AssemblyName");
            result.TargetFramework = Value(properties, "TargetFramework");
            result.NoWarn = Value(properties, "NoWarn");
            result.Nullable = Value(properties, "Nullable");
            result.LangVersion = Empty(Value(properties, "LangVersion"), "latest");
            result.OutputType = Empty(Value(properties, "OutputType"), "Library");

            var intermediate = Value(properties, "IntermediateOutputPath");
            if (intermediate.Length > 0)
            {
                result.IntermediateDirectory = Path.GetFullPath(
                    Path.Combine(Value(properties, "MSBuildProjectDirectory"), intermediate));
            }

            foreach (var symbol in Value(properties, "DefineConstants")
                         .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = symbol.Trim();
                if (trimmed.Length > 0)
                {
                    result.DefineConstants.Add(trimmed);
                }
            }
        }

        if (result.IntermediateDirectory.Length == 0)
        {
            result.IntermediateDirectory = Path.Combine(Path.GetDirectoryName(result.ProjectPath)!, "obj");
        }

        if (!root.TryGetProperty("Items", out var items))
        {
            return;
        }

        if (items.TryGetProperty("Compile", out var compile) && compile.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in compile.EnumerateArray())
            {
                var path = Value(item, "FullPath");
                if (path.Length > 0 && !result.CompileFiles.Contains(path))
                {
                    result.CompileFiles.Add(path);
                }
            }
        }

        if (items.TryGetProperty("ReferencePath", out var references) && references.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in references.EnumerateArray())
            {
                var path = Value(item, "FullPath");
                if (path.Length == 0)
                {
                    continue;
                }

                // A reference to a project of the repository is named, so a session can supply the
                // compilation it holds instead of an assembly another build may have written.
                var project = string.Equals(Value(item, "ReferenceSourceTarget"), "ProjectReference", StringComparison.OrdinalIgnoreCase)
                    ? Value(item, "MSBuildSourceProjectFile")
                    : string.Empty;

                result.References.Add(new ReferenceItem(path, project));
            }
        }
    }

    private static string Value(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Empty,
            _ => value.ToString()
        };
    }

    private static string Empty(string value, string fallback) => value.Length == 0 ? fallback : value;

    private static string First(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return "no message";
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // The answer has been read; a file left behind in the temporary directory is harmless.
        }
        catch (UnauthorizedAccessException)
        {
            // Same reason: never let the cleanup of a query decide the answer of a query.
        }
    }
}

/// <summary>Runs MSBuild of the installed SDK. An interface, so a test drives a query without a process.</summary>
public interface IMsBuild
{
    /// <summary>Runs MSBuild with the arguments and returns its exit code.</summary>
    int Run(IReadOnlyList<string> arguments, string workingDirectory, out string error, CancellationToken cancellationToken);

    /// <summary>The value of one MSBuild property of a project, or an empty string.</summary>
    string Property(string projectPath, string name, CancellationToken cancellationToken);
}

/// <summary>The MSBuild of the installed SDK, started as a process.</summary>
public sealed class MsBuild : IMsBuild
{
    public int Run(IReadOnlyList<string> arguments, string workingDirectory, out string error, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("The dotnet host could not be started.");

        // Both streams are read before the wait, because a full pipe blocks the process that writes it.
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();

        // The wait is sliced so a request that a caller cancels stops the build instead of holding it for
        // the whole timeout: a build of a solution can take minutes, and the answer of a cancelled call
        // is that nobody is waiting for it any more.
        var waited = 0;
        while (!process.WaitForExit(WaitSliceMs))
        {
            waited += WaitSliceMs;
            if (cancellationToken.IsCancellationRequested)
            {
                process.Kill(entireProcessTree: true);
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (waited >= TimeoutMs)
            {
                process.Kill(entireProcessTree: true);
                error = "the build did not answer within "
                        + (TimeoutMs / 1000).ToString(CultureInfo.InvariantCulture) + " s";
                return 1;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        error = errors.GetAwaiter().GetResult() + output.GetAwaiter().GetResult();
        return process.ExitCode;
    }

    public string Property(string projectPath, string name, CancellationToken cancellationToken)
    {
        var output = Path.Combine(Path.GetTempPath(), "ai-assist-property-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var arguments = new List<string>
            {
                "msbuild", projectPath,
                "-getProperty:" + name,
                "-getResultOutputFile:" + output,
                "-v:quiet",
                "-nologo"
            };

            if (Run(arguments, Path.GetDirectoryName(projectPath)!, out _, cancellationToken) != 0 || !File.Exists(output))
            {
                return string.Empty;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(output));
            return document.RootElement.TryGetProperty("Properties", out var properties)
                   && properties.TryGetProperty(name, out var value)
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }
        catch (Exception exception) when (exception is IOException || exception is JsonException)
        {
            return string.Empty;
        }
        finally
        {
            try
            {
                File.Delete(output);
            }
            catch (IOException)
            {
                // Nothing to do: the answer has been read.
            }
        }
    }

    /// <summary>
    /// How long one wait on the process lasts. The build is checked for a cancelled request between the
    /// slices, so a caller that gave up is answered in this time and not after the whole timeout.
    /// </summary>
    private const int WaitSliceMs = 250;

    /// <summary>
    /// A design-time build of one project answers in seconds; a query that has not answered in two
    /// minutes is stuck on a restore or a missing workload, and a caller needs that answer instead of
    /// a request that never returns.
    /// </summary>
    private const int TimeoutMs = 120_000;
}
