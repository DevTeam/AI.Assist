using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>Finds the repository the command works in and its revision.</summary>
public interface IRepositoryLocator
{
    /// <summary>
    /// The repository root of a path: the nearest directory that has <c>.git</c> or a solution file.
    /// A directory that has neither is used as is, so the tool works in a folder that is not a repo.
    /// </summary>
    string FindRoot(string start);

    /// <summary>
    /// <c>HEAD</c> and <c>-dirty</c> when the work tree has changes outside the snapshot. The snapshot
    /// directory is excluded: <c>publish</c> itself writes it, and a commit of that snapshot moves HEAD,
    /// so counting it as a change left every published snapshot dirty and stale at the same time.
    /// Without git the revision is <c>nogit</c>: a reader then knows that the map cannot be checked
    /// against a commit.
    /// </summary>
    string Revision(string root);

    /// <summary>
    /// True when the snapshot of <paramref name="published"/> was only committed since: the published
    /// commit is an ancestor of <paramref name="current"/>, the work tree has no changes outside the
    /// snapshot and every path between the two commits lies under the snapshot directory. That is the
    /// state a repository is in right after <c>publish</c> followed by a commit of <c>.ai/</c>, and the
    /// snapshot is fresh there because the code has not changed.
    /// </summary>
    bool OnlySnapshotAhead(string root, string published, string current);

    /// <summary>Reads every project work directory of the repository, in ordinal order of the name.</summary>
    List<IndexResult> ReadWorkDirectories(string root);
}

/// <summary>The repository of a command and the maps the last build left in it.</summary>
public sealed class RepositoryLocator : IRepositoryLocator
{
    private readonly IServices _services;

    public RepositoryLocator(IServices services)
    {
        _services = services;
    }

    public string FindRoot(string start)
    {
        var directory = _services.Paths.Canonicalize(start);
        var current = directory;
        while (!string.IsNullOrEmpty(current))
        {
            // A linked worktree and a submodule keep `.git` as a file that names the directory of the
            // main checkout, so the marker is a directory or a file. Only the directory form was asked
            // for, and a worktree was not recognised as a repository at all.
            if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git")))
            {
                // Path.GetDirectoryName below returns the separator of the platform, so the walk up
                // returned a mixed path where the first step was canonical; every command prints and
                // compares the root, so it is canonicalized on the way out.
                return _services.Paths.Canonicalize(current);
            }

            // The caller names a directory it believes in, and a build may have removed it a moment
            // ago; an enumeration of a missing directory throws instead of walking on.
            if (Directory.Exists(current))
            {
                try
                {
                    if (Directory.EnumerateFiles(current, "*.slnx").Any() || Directory.EnumerateFiles(current, "*.sln").Any())
                    {
                        return _services.Paths.Canonicalize(current);
                    }
                }
                catch (Exception error) when (current != directory && error is UnauthorizedAccessException or IOException)
                {
                    // A readable directory can sit below a parent that denies enumeration.
                    // Never search beyond that boundary for a broader repository.
                    return directory;
                }
            }
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent;
        }

        return directory;
    }

    public string Revision(string root)
    {
        if (!Directory.Exists(Path.Combine(root, ".git")) && !File.Exists(Path.Combine(root, ".git")))
        {
            return "nogit";
        }

        var head = Run(root, "rev-parse HEAD");
        if (string.IsNullOrEmpty(head))
        {
            return "nogit";
        }

        var status = Run(root, "status --porcelain=v1 -uall -- . \":(exclude)" + IMapSchema.SnapshotDirectory + "\"");

        // The exclude pathspec is understood since Git 1.9. An older Git fails the command, and there the
        // plain status is the answer: a dirty revision is the safer of the two mistakes.
        if (status == null)
        {
            status = Run(root, "status --porcelain=v1 -uall");
        }

        return string.IsNullOrEmpty(status) ? head : head + "-dirty";
    }

    public bool OnlySnapshotAhead(string root, string published, string current)
    {
        if (string.IsNullOrEmpty(published) || string.IsNullOrEmpty(current) || current.EndsWith("-dirty", StringComparison.Ordinal))
        {
            // A change outside the snapshot directory is a change of the code since publish.
            return false;
        }

        var from = CommitOf(published);
        var to = CommitOf(current);
        if (from == null || to == null || string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var ancestor = RunChecked(root, "merge-base --is-ancestor " + from + " " + to);
        if (ancestor == null || ancestor.Value.ExitCode != 0)
        {
            return false;
        }

        // NUL-separated paths so a name with a space or a non-ASCII letter stays one path and never a
        // quoted string a prefix check would misread.
        var diff = RunChecked(root, "diff --name-only -z " + from + " " + to);
        if (diff == null || diff.Value.ExitCode != 0)
        {
            return false;
        }

        var snapshots = IMapSchema.SnapshotDirectory + "/";
        foreach (var path in diff.Value.Output.Split('\0'))
        {
            if (path.Length == 0)
            {
                continue;
            }

            if (!path.StartsWith(snapshots, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public List<IndexResult> ReadWorkDirectories(string root)
    {
        var result = new List<IndexResult>();
        foreach (var directory in _services.MapWriter.EnumerateWorkDirectories(root))
        {
            var index = _services.MapWriter.Read(directory);
            if (!string.IsNullOrEmpty(index.Project))
            {
                result.Add(index);
            }
        }

        return result;
    }

    /// <summary>The commit of a revision, without the <c>-dirty</c> suffix; <c>null</c> when it is not a commit.</summary>
    private static string? CommitOf(string revision)
    {
        var commit = revision.EndsWith("-dirty", StringComparison.Ordinal)
            ? revision.Substring(0, revision.Length - "-dirty".Length)
            : revision;
        if (commit.Length != 40)
        {
            return null;
        }

        foreach (var symbol in commit)
        {
            if (!((symbol >= '0' && symbol <= '9') || (symbol >= 'a' && symbol <= 'f') || (symbol >= 'A' && symbol <= 'F')))
            {
                return null;
            }
        }

        return commit;
    }

    /// <summary>Runs git and returns its trimmed output, or <c>null</c> when git is absent or failed.</summary>
    private string? Run(string workingDirectory, string arguments)
    {
        var result = RunChecked(workingDirectory, arguments);
        return result == null || result.Value.ExitCode != 0 ? null : result.Value.Output.Trim();
    }

    /// <summary>Runs git and returns its exit code and unmodified output, or <c>null</c> when git did not run.</summary>
    private (int ExitCode, string Output)? RunChecked(string workingDirectory, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    return null;
                }

                var output = process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                if (!process.WaitForExit(30000))
                {
                    return null;
                }

                return (process.ExitCode, output);
            }
        }
        catch (Exception exception) when (exception is IOException
                                          || exception is System.ComponentModel.Win32Exception
                                          || exception is InvalidOperationException)
        {
            // No git, or no process to start: a map without a revision is still a readable map.
            return null;
        }
    }
}
