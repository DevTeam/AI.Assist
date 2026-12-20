using System;
using System.Collections.Generic;
using System.Globalization;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>The commands of <c>ai-assist</c>. Each one prints what it changed and returns an exit code.</summary>
public interface ICommands
{
    int Init(string root, bool dryRun);

    int Remove(string root, bool dryRun);

    int Status(string root);

    int Publish(string root, int budget, string generatorVersion);

    int Verify(string root);
}

/// <summary>
/// The commands of <c>ai-assist</c>, over the services of the map. Every dependency arrives through the
/// constructor, so a command is testable with a repository of a temporary directory and no process.
/// </summary>
public sealed class Commands : ICommands
{
    private readonly IServices _services;
    private readonly IRepositoryLocator _repository;
    private readonly IConsole _console;

    public Commands(IServices services, IRepositoryLocator repository, IConsole console)
    {
        _services = services;
        _repository = repository;
        _console = console;
    }

    /// <summary>Installs the instruction block and the skill. Idempotent: a second run changes nothing.</summary>
    public int Init(string root, bool dryRun)
    {
        var block = _services.Assets.Block();
        if (string.IsNullOrEmpty(block))
        {
            _console.WriteError("The embedded agent guidance is missing from this build.");
            return 3;
        }

        var installer = _services.Installers.Create(root);
        List<string> conflicts;
        var changes = installer.Install(_services.Assets.InstallFiles(), block, dryRun, out conflicts);
        var changed = false;
        foreach (var change in changes)
        {
            _console.WriteLine(change.Action + " " + change.Path);
            if (!string.Equals(change.Action, "keep", StringComparison.Ordinal))
            {
                changed = true;
            }
        }

        foreach (var conflict in conflicts)
        {
            _console.WriteError(conflict);
        }

        if (conflicts.Count > 0)
        {
            return 1;
        }

        // A dry run writes nothing, so it must not report the guidance as installed. A second run
        // reports every owned file as keep, and calling that an install would tell a person that
        // something changed when nothing did.
        if (!changed)
        {
            _console.WriteLine("Nothing to do: the guidance is already installed.");
        }
        else if (dryRun)
        {
            _console.WriteLine("Dry run: nothing was written.");
        }
        else
        {
            _console.WriteLine("Guidance installed.");
        }

        return 0;
    }

    /// <summary>Removes only the files the tool owns, and only while they are unchanged.</summary>
    public int Remove(string root, bool dryRun)
    {
        var installer = _services.Installers.Create(root);
        var owned = new List<string>(installer.ReadManifest().Keys);
        if (owned.Count == 0)
        {
            _console.WriteLine("Nothing to remove: no install manifest was found.");
            return 0;
        }

        var block = _services.Assets.Block();
        if (string.IsNullOrEmpty(block))
        {
            _console.WriteError("The embedded agent guidance is missing from this build.");
            return 3;
        }

        foreach (var change in installer.Remove(owned, block, dryRun))
        {
            _console.WriteLine(change.Action + " " + change.Path);
        }

        return 0;
    }

    /// <summary>Shows what the last build wrote and whether its snapshot matches the current revision.</summary>
    public int Status(string root)
    {
        var revision = _repository.Revision(root);
        _console.WriteLine("Repository: " + root);
        _console.WriteLine("Revision:   " + revision);

        var projects = _repository.ReadWorkDirectories(root);
        if (projects.Count == 0)
        {
            _console.WriteLine("Work directories: none. Run dotnet build to create obj/ai/.");
        }
        else
        {
            _console.WriteLine("Work directories:");
            foreach (var project in projects)
            {
                _console.WriteLine("  " + project.Project + (project.Framework.Length == 0 ? string.Empty : " [" + project.Framework + "]") + ": "
                                   + project.Files.Count.ToString(CultureInfo.InvariantCulture) + " files, "
                                   + project.Symbols.Count.ToString(CultureInfo.InvariantCulture) + " declarations, role " + project.Role
                                   + ", fingerprint " + Short(project.Fingerprint));
            }
        }

        var manifest = _services.SnapshotWriter.Read(root);
        if (manifest == null)
        {
            _console.WriteLine("Snapshot:   missing. Run dotnet ai-assist publish.");
            return 0;
        }

        _console.WriteLine("Snapshot:   " + manifest.Projects.Length.ToString(CultureInfo.InvariantCulture)
                           + " projects, " + manifest.MapChars.ToString(CultureInfo.InvariantCulture) + " chars of MAP.md");
        _console.WriteLine("Snapshot revision: " + manifest.Revision);
        _console.WriteLine(Fresh(manifest, projects, revision, root) ? "State:      fresh" : "State:      stale, run dotnet ai-assist publish");
        return 0;
    }

    /// <summary>Writes the snapshot from the work directories of the last build.</summary>
    public int Publish(string root, int budget, string generatorVersion)
    {
        var projects = _repository.ReadWorkDirectories(root);
        if (projects.Count == 0)
        {
            _console.WriteError("No work directories found. Run dotnet build first.");
            return 1;
        }

        var revision = _repository.Revision(root);
        var map = _services.Aggregator.Aggregate(projects, revision);
        foreach (var diagnostic in map.Diagnostics)
        {
            _console.WriteError("warning: " + diagnostic);
        }

        var manifest = _services.SnapshotWriter.Write(root, map, generatorVersion, budget);
        var agentsBlock = _services.Assets.Block();
        if (!string.IsNullOrEmpty(agentsBlock))
        {
            _services.SnapshotWriter.WriteBlock(root, agentsBlock);
        }

        _console.WriteLine("Published " + manifest.Projects.Length.ToString(CultureInfo.InvariantCulture)
                           + " projects into " + IMapSchema.SnapshotDirectory + "/");

        var rendered = _services.Renderer.Render(map, budget);
        if (rendered.Truncated)
        {
            _console.WriteLine("MAP.md was cut at its budget: the full list stays in " + IMapSchema.SnapshotDirectory + "/symbols/.");
        }

        return 0;
    }

    /// <summary>
    /// Fails when the snapshot was built from another revision or from other inputs. This is what a CI
    /// job runs, so an agent never reads a map of code that has already changed.
    /// </summary>
    public int Verify(string root)
    {
        var manifest = _services.SnapshotWriter.Read(root);
        if (manifest == null)
        {
            _console.WriteError("No snapshot found in " + IMapSchema.SnapshotDirectory + "/. Run dotnet ai-assist publish.");
            return 1;
        }

        var revision = _repository.Revision(root);
        var projects = _repository.ReadWorkDirectories(root);
        if (!Fresh(manifest, projects, revision, root))
        {
            _console.WriteError("The snapshot is stale: revision " + manifest.Revision + " was published, the repository is at " + revision + ".");
            return 1;
        }

        if (manifest.SchemaVersion != IMapSchema.SchemaVersion)
        {
            _console.WriteError("The snapshot has schema version " + manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture)
                                + ", this tool reads " + IMapSchema.SchemaVersion.ToString(CultureInfo.InvariantCulture) + ".");
            return 1;
        }

        if (!DiFresh(manifest, projects))
        {
            _console.WriteError("The snapshot holds facts of a container generator that another build has replaced. Run dotnet ai-assist publish.");
            return 1;
        }

        _console.WriteLine("The snapshot is fresh: " + manifest.Projects.Length.ToString(CultureInfo.InvariantCulture)
                           + " projects at revision " + manifest.Revision + ".");
        return 0;
    }

    /// <summary>
    /// True when every project of the snapshot still reports the same facts as the work directory.
    /// The comparison itself lives in the services, so the CLI and a test ask the same object.
    /// </summary>
    private bool DiFresh(SolutionManifest manifest, List<IndexResult> projects)
    {
        var mismatch = _services.Consistency.DiMismatch(manifest, projects);
        if (mismatch == null)
        {
            return true;
        }

        _console.WriteError("The facts of project " + mismatch + " differ from the snapshot.");
        return false;
    }

    private bool Fresh(SolutionManifest manifest, List<IndexResult> projects, string revision, string root)
    {
        // A commit of the published snapshot moves HEAD without changing the code, so a snapshot whose
        // publication is only behind by commits of the snapshot directory is fresh: the alternative
        // left every committed snapshot stale the moment it was committed.
        if (!string.Equals(manifest.Revision, revision, StringComparison.Ordinal)
            && !_repository.OnlySnapshotAhead(root, manifest.Revision, revision))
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
            byName[Target(project.Project, project.Framework)] = project;
        }

        foreach (var project in manifest.Projects)
        {
            IndexResult? current;
            if (!byName.TryGetValue(Target(project.Project, project.Framework), out current))
            {
                return false;
            }

            if (!string.Equals(project.Fingerprint, current.Fingerprint, StringComparison.Ordinal))
            {
                return false;
            }
        }

        var aggregated = _services.Aggregator.Aggregate(projects, revision);
        return string.Equals(aggregated.Fingerprint, manifest.Fingerprint, StringComparison.Ordinal);
    }

    private string Short(string value) => value.Length <= 12 ? value : value.Substring(0, 12);

    /// <summary>
    /// A project and the framework it was built for. A multi-targeted project is several maps, so the
    /// name of the project alone no longer finds one of them.
    /// </summary>
    private static string Target(string project, string framework) =>
        framework.Length == 0 ? project : project + "|" + framework;
}
