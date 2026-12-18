using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    /// <c>HEAD</c> and <c>-dirty</c> when the work tree has changes. Without git the revision is
    /// <c>nogit</c>: a reader then knows that the map cannot be checked against a commit.
    /// </summary>
    string Revision(string root);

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
                return current;
            }

            // The caller names a directory it believes in, and a build may have removed it a moment
            // ago; an enumeration of a missing directory throws instead of walking on.
            if (Directory.Exists(current))
            {
                var solutions = Directory.GetFiles(current, "*.slnx");
                if (solutions.Length == 0)
                {
                    solutions = Directory.GetFiles(current, "*.sln");
                }

                if (solutions.Length > 0)
                {
                    return current;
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

        var status = Run(root, "status --porcelain=v1 -uall");
        return string.IsNullOrEmpty(status) ? head! : head + "-dirty";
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

    /// <summary>Runs git and returns its trimmed output, or <c>null</c> when git is absent or failed.</summary>
    private string? Run(string workingDirectory, string arguments)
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

                return process.ExitCode == 0 ? output.Trim() : null;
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
