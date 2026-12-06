using System.Runtime.CompilerServices;

namespace AI.Assist.Build.Core;

/// <summary>Resolves the directories of the repository from the location of the build assembly.</summary>
class Env
{
    public string GetPath(PathType pathType)
    {
        var root = SolutionDirectory();
        switch (pathType)
        {
            case PathType.SolutionDirectory:
                return root;
            case PathType.SourceDirectory:
                return Path.Combine(root, "src");
            case PathType.TestsDirectory:
                return Path.Combine(root, "tests");
            case PathType.PackagesDirectory:
                return Path.Combine(root, ".packages");
            case PathType.SampleDirectory:
                return Path.Combine(root, "samples");
            default:
                throw new ArgumentOutOfRangeException(nameof(pathType), pathType, null);
        }
    }

    /// <summary>
    /// The repository root is the nearest ancestor that holds the solution file. A built tool can be
    /// started from any directory, so the search never relies on the current directory.
    /// </summary>
    private static string SolutionDirectory()
    {
        var start = Path.GetDirectoryName(typeof(Env).Assembly.Location) ?? Directory.GetCurrentDirectory();
        var current = start;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "AI.Assist.slnx")))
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

        throw new InvalidOperationException("Could not find AI.Assist.slnx above " + start);
    }
}
