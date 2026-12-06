using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace AI.Assist.Cli;

/// <summary>
/// Keeps <c>obj/ai</c> current while a person edits code outside a build loop. An IDE that runs
/// design-time builds refreshes the map on its own; this command covers the rest, such as an editor
/// that only compiles when asked. A save starts the same design-time compilation the IDE performs,
/// once per project, and the task inside it does nothing when nothing meaningful changed.
/// </summary>
public sealed class Watcher
{
    /// <summary>A formatter saves a file several times in a row; one compilation per pause is enough.</summary>
    private const int DebounceMs = 500;

    private static readonly string[] IgnoredSegments = ["obj", "bin", "artifacts", "node_modules", ".git", ".vs", ".idea"];

    private readonly string _root;
    private readonly TextWriter _out;
    private readonly TextWriter _error;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _due = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly List<Project> _projects;

    public Watcher(string root, TextWriter output, TextWriter error)
    {
        _root = root;
        _out = output;
        _error = error;
        _projects = FindProjects(root);
    }

    /// <summary>Runs until the console receives Ctrl+C. Returns a process exit code.</summary>
    public int Run(bool verbose)
    {
        if (_projects.Count == 0)
        {
            _error.WriteLine("No project files under " + _root + ". The map needs a project to describe.");
            return 1;
        }

        foreach (var project in _projects)
        {
            if (!Directory.Exists(project.Directory))
            {
                continue;
            }

            var watcher = new FileSystemWatcher(project.Directory)
            {
                IncludeSubdirectories = true,
                Filter = "*.cs",
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
            };

            watcher.Changed += (_, e) => Touch(e.FullPath);
            watcher.Created += (_, e) => Touch(e.FullPath);
            watcher.Renamed += (_, e) => Touch(e.FullPath);
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }

        // These files decide how the sources are read, so a change there rebuilds every project.
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", ".editorconfig" })
        {
            var path = Path.Combine(_root, name);
            if (!File.Exists(path))
            {
                continue;
            }

            var watcher = new FileSystemWatcher(_root)
            {
                Filter = name,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size
            };

            watcher.Changed += (_, _) => TouchAll();
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            _stop.Set();
        };

        _out.WriteLine("Watching " + _projects.Count.ToString(CultureInfo.InvariantCulture)
                       + " project(s) under " + _root + ". Press Ctrl+C to stop.");

        // A first pass writes what a build would have written, so an editor that opens a repository
        // without building it still finds a map.
        foreach (var project in _projects)
        {
            Compile(project, verbose);
        }

        while (!_stop.Wait(DebounceMs))
        {
            List<Project> ready;
            lock (_gate)
            {
                var now = DateTime.UtcNow;
                ready = _projects.Where(project => _due.TryGetValue(project.Path, out var at) && (now - at).TotalMilliseconds >= DebounceMs).ToList();
                foreach (var project in ready)
                {
                    _due.Remove(project.Path);
                }
            }

            foreach (var project in ready)
            {
                Compile(project, verbose);
            }
        }

        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }

        _out.WriteLine("Stopped.");
        return 0;
    }

    private void Touch(string path)
    {
        if (IsIgnored(path))
        {
            return;
        }

        foreach (var project in _projects)
        {
            if (path.StartsWith(project.Directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                lock (_gate)
                {
                    _due[project.Path] = DateTime.UtcNow;
                }

                return;
            }
        }
    }

    private void TouchAll()
    {
        lock (_gate)
        {
            foreach (var project in _projects)
            {
                _due[project.Path] = DateTime.UtcNow;
            }
        }
    }

    private bool IsIgnored(string path)
    {
        var relative = path.Length > _root.Length ? path.Substring(_root.Length) : path;
        return relative
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => IgnoredSegments.Contains(segment, StringComparer.OrdinalIgnoreCase));
    }

    private void Compile(Project project, bool verbose)
    {
        var before = Manifest(project);
        var output = Build(project);
        if (output == null)
        {
            _error.WriteLine("AI.Assist: could not start the build of " + project.Name + ".");
            return;
        }

        var after = Manifest(project);
        if (output.Value.ExitCode != 0)
        {
            // A save often leaves the code half-written. The task still maps what parses, so this is
            // reported once and does not stop the watcher.
            var message = FirstError(output.Value.Text);
            if (message != null)
            {
                _error.WriteLine("AI.Assist: " + project.Name + ": " + message);
            }
        }

        if (before == null && after != null)
        {
            _out.WriteLine("AI.Assist: " + project.Name + " indexed.");
        }
        else if (before != after)
        {
            _out.WriteLine("AI.Assist: " + project.Name + " updated.");
        }
        else if (verbose)
        {
            _out.WriteLine("AI.Assist: " + project.Name + " is already up to date.");
        }
    }

    /// <summary>The manifest text of a project, used only to tell whether this save changed anything.</summary>
    private static string? Manifest(Project project)
    {
        try
        {
            return File.Exists(project.Manifest) ? File.ReadAllText(project.Manifest) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static (int ExitCode, string Text)? Build(Project project)
    {
        try
        {
            var info = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = project.Directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            // The same arguments an IDE passes for a design-time build: no compiler run, no output
            // files, only the reference resolution the map needs.
            foreach (var argument in new[]
                     {
                         "msbuild", project.Path, "-t:Compile",
                         "-p:DesignTimeBuild=true",
                         "-p:BuildingInsideVisualStudio=true",
                         "-p:SkipCompilerExecution=true",
                         "-p:ProvideCommandLineArgs=true",
                         "-v:quiet", "-nologo"
                     })
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info);
            if (process == null)
            {
                return null;
            }

            var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, text);
        }
        catch (Exception exception) when (exception is IOException || exception is System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string? FirstError(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            if (line.Contains(" error ", StringComparison.Ordinal))
            {
                return line.Trim();
            }
        }

        return null;
    }

    private static List<Project> FindProjects(string root)
    {
        var result = new List<Project>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var path in Directory.EnumerateFiles(root, "*.csproj", options))
        {
            var relative = path.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
            if (relative.Split(Path.DirectorySeparatorChar).Any(segment => IgnoredSegments.Contains(segment, StringComparer.OrdinalIgnoreCase)))
            {
                continue;
            }

            var name = Path.GetFileNameWithoutExtension(path);
            var directory = Path.GetDirectoryName(path)!;
            result.Add(new Project(path, name, directory, Path.Combine(directory, "obj", "ai", name, "manifest.json")));
        }

        result.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return result;
    }

    private sealed record Project(string Path, string Name, string Directory, string Manifest);
}
