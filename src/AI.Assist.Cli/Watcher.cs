using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using AI.Assist.Abstractions;

namespace AI.Assist.Cli;

/// <summary>
/// Keeps <c>obj/ai</c> current while a person edits code outside a build loop. An IDE that runs
/// design-time builds refreshes the map on its own; this command covers the rest, such as an editor
/// that only compiles when asked. A save starts the same design-time compilation the IDE performs,
/// once per project, and the task inside it does nothing when nothing meaningful changed.
/// </summary>
public interface IWatcher
{
    /// <summary>Runs until the console receives Ctrl+C. Returns a process exit code.</summary>
    int Run(bool verbose);
}

/// <summary>The file watcher that rebuilds the map of a project after a save.</summary>
public sealed class Watcher : IWatcher
{
    /// <summary>A formatter saves a file several times in a row; one compilation per pause is enough.</summary>
    private const int DebounceMs = 500;

    private readonly string[] _ignoredSegments = ["obj", "bin", "artifacts", "node_modules", ".git", ".vs", ".idea"];

    /// <summary>
    /// Files whose content changes how every source below them is read or bound. A map built with the
    /// old rules is worse than no map, so a change here rebuilds every project of the directory.
    /// </summary>
    private readonly string[] _configurationNames =
    [
        ".editorconfig",
        ".globalconfig",
        "Directory.Build.props",
        "Directory.Build.targets",
        "global.json"
    ];

    private readonly string _root;
    private readonly IMapPaths _paths;
    private readonly IConsole _console;
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _due = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly List<Project> _projects;

    public Watcher(string root, IMapPaths paths, IConsole console)
    {
        _root = root;
        _paths = paths;
        _console = console;
        _projects = FindProjects(root);
    }

    public int Run(bool verbose)
    {
        if (_projects.Count == 0)
        {
            _console.WriteError("No project files under " + _root + ". The map needs a project to describe.");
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

            // A deletion is the reason the watcher exists: Deleting never raises Changed, and a map
            // that keeps the card of a removed file is a map an agent cannot trust.
            watcher.Changed += (_, e) => Touch(e.FullPath);
            watcher.Created += (_, e) => Touch(e.FullPath);
            watcher.Deleted += (_, e) => Touch(e.FullPath);
            watcher.Renamed += (_, e) =>
            {
                Touch(e.OldFullPath);
                Touch(e.FullPath);
            };
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }

        // A configuration file may appear, change or disappear anywhere in the tree during a session:
        // a new .editorconfig in a subfolder decides how the sources below it are read, and a project
        // file gained or lost from a folder changes what the map should describe.
        var configurationWatcher = new FileSystemWatcher(_root)
        {
            IncludeSubdirectories = true,
            Filter = "*.*",
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size
        };

        configurationWatcher.Changed += (_, e) => TouchConfiguration(e.FullPath);
        configurationWatcher.Created += (_, e) => TouchConfiguration(e.FullPath);
        configurationWatcher.Deleted += (_, e) => TouchConfiguration(e.FullPath);
        configurationWatcher.Renamed += (_, e) =>
        {
            TouchConfiguration(e.OldFullPath);
            TouchConfiguration(e.FullPath);
        };
        configurationWatcher.Error += (_, e) =>
            _console.WriteError("AI.Assist: cannot watch the repository, a change may be missed: " + e.GetException().Message);
        configurationWatcher.EnableRaisingEvents = true;
        _watchers.Add(configurationWatcher);

        Console.CancelKeyPress += OnCancel;

        _console.WriteLine("Watching " + _projects.Count.ToString(CultureInfo.InvariantCulture)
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
                ready = [];
                foreach (var project in _projects)
                {
                    DateTime at;
                    if (_due.TryGetValue(project.Path, out at) && (now - at).TotalMilliseconds >= DebounceMs)
                    {
                        ready.Add(project);
                    }
                }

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

        Console.CancelKeyPress -= OnCancel;
        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }

        _console.WriteLine("Stopped.");
        return 0;
    }

    private void OnCancel(object? sender, ConsoleCancelEventArgs args)
    {
        args.Cancel = true;
        _stop.Set();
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

    /// <summary>
    /// A configuration file or a project file changed. A file in a folder below the root rebuilds the
    /// projects of that folder and of everything below it; a rename or a creation can move the boundary,
    /// so a project appearing in the tree is picked up by the next pass over the directory.
    /// </summary>
    private void TouchConfiguration(string path)
    {
        if (IsIgnored(path))
        {
            return;
        }

        var isProject = string.Equals(Path.GetExtension(path), ".csproj", StringComparison.OrdinalIgnoreCase);
        if (!isProject && !IsConfigurationName(Path.GetFileName(path)))
        {
            return;
        }

        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || !_paths.IsWithin(_root, directory))
        {
            return;
        }

        if (isProject)
        {
            TouchAll();
            return;
        }

        lock (_gate)
        {
            foreach (var project in _projects)
            {
                if (_paths.IsWithin(directory, project.Directory))
                {
                    _due[project.Path] = DateTime.UtcNow;
                }
            }
        }
    }

    private bool IsConfigurationName(string name)
    {
        foreach (var candidate in _configurationNames)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsIgnoredSegment(string segment)
    {
        foreach (var ignored in _ignoredSegments)
        {
            if (string.Equals(ignored, segment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsIgnored(string path)
    {
        var relative = path.Length > _root.Length ? path.Substring(_root.Length) : path;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (IsIgnoredSegment(segment))
            {
                return true;
            }
        }

        return false;
    }

    private void Compile(Project project, bool verbose)
    {
        var before = Manifest(project);
        var output = Build(project);
        if (output == null)
        {
            _console.WriteError("AI.Assist: could not start the build of " + project.Name + ".");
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
                _console.WriteError("AI.Assist: " + project.Name + ": " + message);
            }
        }

        if (before == null && after != null)
        {
            _console.WriteLine("AI.Assist: " + project.Name + " indexed.");
        }
        else if (before != after)
        {
            _console.WriteLine("AI.Assist: " + project.Name + " updated.");
        }
        else if (verbose && output.Value.ExitCode == 0)
        {
            // A build that failed proves nothing about the map, so a project whose manifest did not
            // move is not called up to date: the error above is the only true statement about it.
            _console.WriteLine("AI.Assist: " + project.Name + " is already up to date.");
        }
    }

    /// <summary>The manifest text of a project, used only to tell whether this save changed anything.</summary>
    private string? Manifest(Project project)
    {
        // A project built for several frameworks writes one map per framework beneath its work
        // directory; a project of one framework writes one map there. Comparing all of them tells a
        // change of any framework apart from a save that left every map as it was.
        var text = new StringBuilder();
        foreach (var path in project.Manifests)
        {
            try
            {
                if (File.Exists(path))
                {
                    text.Append(path).Append('\n').Append(File.ReadAllText(path)).Append('\n');
                }
            }
            catch (IOException)
            {
                return null;
            }
        }

        return text.Length == 0 ? null : text.ToString();
    }

    private (int ExitCode, string Text)? Build(Project project)
    {
        // The design-time build of a project that names several frameworks needs one of them: without
        // a framework MSBuild knows no Compile target and answers MSB4057, so the project ran no build
        // and wrote no map while the watcher called it up to date. A project of one framework runs the
        // command exactly as documented, without choosing its framework.
        if (project.Frameworks.Length == 0)
        {
            return Build(project, string.Empty);
        }

        var exitCode = 0;
        var text = new StringBuilder();
        foreach (var framework in project.Frameworks)
        {
            var result = Build(project, framework);
            if (result == null)
            {
                return null;
            }

            if (result.Value.ExitCode != 0 && exitCode == 0)
            {
                exitCode = result.Value.ExitCode;
            }

            text.Append(result.Value.Text);
        }

        return (exitCode, text.ToString());
    }

    private (int ExitCode, string Text)? Build(Project project, string framework)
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

            if (framework.Length > 0)
            {
                info.ArgumentList.Add("-p:TargetFramework=" + framework);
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
        catch (Exception exception) when (exception is IOException
                                          || exception is System.ComponentModel.Win32Exception
                                          || exception is InvalidOperationException)
        {
            return null;
        }
    }

    private string? FirstError(string text)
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

    private List<Project> FindProjects(string root)
    {
        var result = new List<Project>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var path in Directory.EnumerateFiles(root, "*.csproj", options))
        {
            var relative = path.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
            var ignored = false;
            foreach (var segment in relative.Split(Path.DirectorySeparatorChar))
            {
                if (IsIgnoredSegment(segment))
                {
                    ignored = true;
                    break;
                }
            }

            if (ignored)
            {
                continue;
            }

            var name = Path.GetFileNameWithoutExtension(path);
            var directory = Path.GetDirectoryName(path)!;
            var frameworks = Frameworks(path);
            result.Add(new Project(path, name, directory, frameworks));
        }

        result.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return result;
    }

    /// <summary>
    /// The frameworks a project names, in the order the project lists them; empty for a project of one
    /// framework. The value is read from MSBuild rather than from the project file, because a
    /// Directory.Build.props or an imported file can declare it just as well as the project itself.
    /// </summary>
    private string[] Frameworks(string projectPath)
    {
        try
        {
            var info = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(projectPath)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (var argument in new[] { "msbuild", projectPath, "-getProperty:TargetFrameworks", "-nologo" })
            {
                info.ArgumentList.Add(argument);
            }

            using var process = Process.Start(info);
            if (process == null)
            {
                return [];
            }

            var text = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                return [];
            }

            var frameworks = new List<string>();
            foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var name = part.Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                var seen = false;
                foreach (var known in frameworks)
                {
                    if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase))
                    {
                        seen = true;
                        break;
                    }
                }

                if (!seen)
                {
                    frameworks.Add(name);
                }
            }

            return frameworks.ToArray();
        }
        catch (Exception exception) when (exception is IOException
                                          || exception is System.ComponentModel.Win32Exception
                                          || exception is InvalidOperationException)
        {
            return [];
        }
    }

    private sealed record Project(string Path, string Name, string Directory, string[] Frameworks)
    {
        /// <summary>
        /// The manifests of the project, one per framework when it names several and one in its work
        /// directory otherwise, exactly as the map task writes them.
        /// </summary>
        public IEnumerable<string> Manifests
        {
            get
            {
                var work = System.IO.Path.Combine(Directory, "obj", "ai", Name);
                if (Frameworks.Length == 0)
                {
                    yield return System.IO.Path.Combine(work, "manifest.json");
                    yield break;
                }

                foreach (var framework in Frameworks)
                {
                    yield return System.IO.Path.Combine(work, framework, "manifest.json");
                }
            }
        }
    }
}
