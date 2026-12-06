using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>The commands of <c>ai-assist</c>. Each one prints what it changed and returns an exit code.</summary>
public sealed class Commands
{
    private readonly TextWriter _out;
    private readonly TextWriter _error;

    public Commands(TextWriter output, TextWriter error)
    {
        _out = output;
        _error = error;
    }

    /// <summary>Installs the instruction block and the skill. Idempotent: a second run changes nothing.</summary>
    public int Init(string root, bool dryRun)
    {
        var block = Assets.Block();
        if (string.IsNullOrEmpty(block))
        {
            _error.WriteLine("The embedded agent guidance is missing from this build.");
            return 3;
        }

        var installer = new AgentsInstaller(root);
        List<string> conflicts;
        var changes = installer.Install(Assets.InstallFiles(), block!, dryRun, out conflicts);
        foreach (var change in changes)
        {
            _out.WriteLine(change.Action + " " + change.Path);
        }

        foreach (var conflict in conflicts)
        {
            _error.WriteLine(conflict);
        }

        if (conflicts.Count > 0)
        {
            return 1;
        }

        _out.WriteLine(changes.Count == 0 ? "Nothing to do: the guidance is already installed." : "Guidance installed.");
        return 0;
    }

    /// <summary>Removes only the files the tool owns, and only while they are unchanged.</summary>
    public int Remove(string root, bool dryRun)
    {
        var installer = new AgentsInstaller(root);
        var owned = new List<string>(installer.ReadManifest().Keys);
        if (owned.Count == 0)
        {
            _out.WriteLine("Nothing to remove: no install manifest was found.");
            return 0;
        }

        var block = Assets.Block();
        if (string.IsNullOrEmpty(block))
        {
            _error.WriteLine("The embedded agent guidance is missing from this build.");
            return 3;
        }

        foreach (var change in installer.Remove(owned, block!, dryRun))
        {
            _out.WriteLine(change.Action + " " + change.Path);
        }

        return 0;
    }

    /// <summary>Shows what the last build wrote and whether its snapshot matches the current revision.</summary>
    public int Status(string root)
    {
        var revision = Repository.Revision(root);
        _out.WriteLine("Repository: " + root);
        _out.WriteLine("Revision:   " + revision);

        var projects = Repository.ReadWorkDirectories(root);
        if (projects.Count == 0)
        {
            _out.WriteLine("Work directories: none. Run dotnet build to create obj/ai/.");
        }
        else
        {
            _out.WriteLine("Work directories:");
            foreach (var project in projects)
            {
                _out.WriteLine("  " + project.Project + ": "
                               + project.Files.Count.ToString(CultureInfo.InvariantCulture) + " files, "
                               + project.Symbols.Count.ToString(CultureInfo.InvariantCulture) + " declarations, role " + project.Role
                               + ", fingerprint " + Short(project.Fingerprint));
            }
        }

        var manifest = SnapshotWriter.Read(root);
        if (manifest == null)
        {
            _out.WriteLine("Snapshot:   missing. Run dotnet ai-assist publish.");
            return 0;
        }

        _out.WriteLine("Snapshot:   " + manifest.Projects.Length.ToString(CultureInfo.InvariantCulture)
                       + " projects, " + manifest.MapChars.ToString(CultureInfo.InvariantCulture) + " chars of MAP.md");
        _out.WriteLine("Snapshot revision: " + manifest.Revision);
        _out.WriteLine(Fresh(manifest, projects, revision) ? "State:      fresh" : "State:      stale, run dotnet ai-assist publish");
        return 0;
    }

    /// <summary>Writes the snapshot from the work directories of the last build.</summary>
    public int Publish(string root, int budget, string generatorVersion)
    {
        var projects = Repository.ReadWorkDirectories(root);
        if (projects.Count == 0)
        {
            _error.WriteLine("No work directories found. Run dotnet build first.");
            return 1;
        }

        var revision = Repository.Revision(root);
        var map = new SolutionAggregator().Aggregate(projects, revision);
        foreach (var diagnostic in map.Diagnostics)
        {
            _error.WriteLine("warning: " + diagnostic);
        }

        var manifest = new SnapshotWriter().Write(root, map, generatorVersion, budget);
        var agentsBlock = Assets.Block();
        if (!string.IsNullOrEmpty(agentsBlock))
        {
            SnapshotWriter.WriteBlock(root, agentsBlock!);
        }

        _out.WriteLine("Published " + manifest.Projects.Length.ToString(CultureInfo.InvariantCulture)
                       + " projects into " + MapSchema.SnapshotDirectory + "/");

        if (manifest.MapChars > budget)
        {
            _error.WriteLine("warning: MAP.md is larger than its budget of "
                             + budget.ToString(CultureInfo.InvariantCulture) + " characters.");
        }

        var rendered = new MapRenderer(budget).Render(map);
        if (rendered.Truncated)
        {
            _out.WriteLine("MAP.md was cut at its budget: the full list stays in " + MapSchema.SnapshotDirectory + "/symbols/.");
        }

        return 0;
    }

    /// <summary>
    /// Fails when the snapshot was built from another revision or from other inputs. This is what a CI
    /// job runs, so an agent never reads a map of code that has already changed.
    /// </summary>
    public int Verify(string root)
    {
        var manifest = SnapshotWriter.Read(root);
        if (manifest == null)
        {
            _error.WriteLine("No snapshot found in " + MapSchema.SnapshotDirectory + "/. Run dotnet ai-assist publish.");
            return 1;
        }

        var revision = Repository.Revision(root);
        var projects = Repository.ReadWorkDirectories(root);
        if (!Fresh(manifest, projects, revision))
        {
            _error.WriteLine("The snapshot is stale: revision " + manifest.Revision + " was published, the repository is at " + revision + ".");
            return 1;
        }

        if (manifest.SchemaVersion != MapSchema.SchemaVersion)
        {
            _error.WriteLine("The snapshot has schema version " + manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture)
                             + ", this tool reads " + MapSchema.SchemaVersion.ToString(CultureInfo.InvariantCulture) + ".");
            return 1;
        }

        _out.WriteLine("The snapshot is fresh: " + manifest.Projects.Length.ToString(CultureInfo.InvariantCulture)
                       + " projects at revision " + manifest.Revision + ".");
        return 0;
    }

    private static bool Fresh(SolutionManifest manifest, List<IndexResult> projects, string revision)
    {
        if (!string.Equals(manifest.Revision, revision, StringComparison.Ordinal))
        {
            return false;
        }

        if (manifest.Projects.Length != projects.Count)
        {
            return false;
        }

        var byName = new Dictionary<string, IndexResult>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            byName[project.Project] = project;
        }

        foreach (var project in manifest.Projects)
        {
            IndexResult? current;
            if (!byName.TryGetValue(project.Project, out current))
            {
                return false;
            }

            if (!string.Equals(project.Fingerprint, current!.Fingerprint, StringComparison.Ordinal))
            {
                return false;
            }
        }

        var aggregated = new SolutionAggregator().Aggregate(projects, revision);
        return string.Equals(aggregated.Fingerprint, manifest.Fingerprint, StringComparison.Ordinal);
    }

    private static string Short(string value) => value.Length <= 12 ? value : value.Substring(0, 12);
}
