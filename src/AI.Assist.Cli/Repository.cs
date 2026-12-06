using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>Finds the repository the command works in and its revision.</summary>
public static class Repository
{
    /// <summary>
    /// The repository root of a path: the nearest directory that has <c>.git</c> or a solution file.
    /// A directory that has neither is used as is, so the tool works in a folder that is not a repo.
    /// </summary>
    public static string FindRoot(string start)
    {
        var directory = Path.GetFullPath(start);
        var current = directory;
        while (!string.IsNullOrEmpty(current))
        {
            if (Directory.Exists(Path.Combine(current, ".git")))
            {
                return current;
            }

            var solutions = Directory.GetFiles(current, "*.slnx");
            if (solutions.Length == 0)
            {
                solutions = Directory.GetFiles(current, "*.sln");
            }

            if (solutions.Length > 0)
            {
                return current;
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

    /// <summary>
    /// <c>HEAD</c> and <c>-dirty</c> when the work tree has changes. Without git the revision is
    /// <c>nogit</c>: a reader then knows that the map cannot be checked against a commit.
    /// </summary>
    public static string Revision(string root)
    {
        if (!Directory.Exists(Path.Combine(root, ".git")))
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

    public static string? Run(string workingDirectory, string arguments)
    {
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using (var process = System.Diagnostics.Process.Start(startInfo))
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
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Reads every project work directory of the repository, in ordinal order of the name.</summary>
    public static List<IndexResult> ReadWorkDirectories(string root)
    {
        var result = new List<IndexResult>();
        foreach (var directory in MapWriter.EnumerateWorkDirectories(root))
        {
            var index = MapWriter.Read(directory);
            if (!string.IsNullOrEmpty(index.Project))
            {
                result.Add(index);
            }
        }

        return result;
    }
}
