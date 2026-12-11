using System;
using System.IO;

namespace AI.Assist.Tests;

/// <summary>
/// Finds the repository a test runs in, from the output directory of the test assembly. A test reads the
/// files of the repository itself — the targets file, a project file — and must not depend on the current
/// directory of the runner, which is why the search is an object the test holds once.
/// </summary>
public sealed class RepositoryLocations
{
    private readonly Lazy<string> _root;

    public RepositoryLocations()
    {
        _root = new Lazy<string>(Find);
    }

    /// <summary>The directory of the repository, found from the test output directory.</summary>
    public string Root => _root.Value;

    private string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "AI.Assist.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory == null)
        {
            throw new InvalidOperationException("The repository root was not found from " + AppContext.BaseDirectory + ".");
        }

        return directory.FullName;
    }
}
