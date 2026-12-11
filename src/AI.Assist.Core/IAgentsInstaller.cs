using System.Collections.Generic;

namespace AI.Assist.Core;

/// <summary>The outcome of one install or remove step, so a caller can report it without re-reading files.</summary>
public sealed class InstallChange
{
    public InstallChange(string path, string action)
    {
        Path = path;
        Action = action;
    }

    /// <summary>Repository-relative path, with forward slashes.</summary>
    public string Path { get; }

    /// <summary>install, update, remove, keep or skip.</summary>
    public string Action { get; }
}

/// <summary>
/// Installs the guidance of the tool into a repository without ever overwriting a file it does not
/// own. Ownership is a SHA256 manifest, so a hand-edited file is kept and reported instead of lost.
/// </summary>
public interface IAgentsInstaller
{
    List<InstallChange> Install(IEnumerable<KeyValuePair<string, string>> files, string block, bool dryRun, out List<string> conflicts);

    List<InstallChange> Remove(IEnumerable<string> ownedPaths, string block, bool dryRun);

    /// <summary>Paths the tool installed, as recorded by the manifest.</summary>
    Dictionary<string, string> ReadManifest();
}

/// <summary>The factory of an installer for one repository, so a command receives the dependency and
/// not a path it has to wrap into a service itself.</summary>
public interface IAgentsInstallerFactory
{
    IAgentsInstaller Create(string repositoryRoot);
}
