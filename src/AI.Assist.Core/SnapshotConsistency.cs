using System;
using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Compares what a snapshot claims with what the work directories of the last build hold. The facts of a
/// container generator are another tool's statement, so the comparison is only of the fingerprint the
/// generator wrote: the map never re-reads nor re-derives the graph, and a reader either sees the graph
/// the build produced or is told that the snapshot describes another build.
/// </summary>
public interface ISnapshotConsistency
{
    /// <summary>
    /// The name of the first project, in ordinal order, whose facts differ between the snapshot and the
    /// work directory; <c>null</c> when every project agrees. A project that has no facts in either
    /// place agrees with itself.
    /// </summary>
    string? DiMismatch(SolutionManifest manifest, IEnumerable<IndexResult> projects);
}

/// <summary>The comparison of a snapshot with the work directories it was published from.</summary>
public sealed class SnapshotConsistency : ISnapshotConsistency
{
    public string? DiMismatch(SolutionManifest manifest, IEnumerable<IndexResult> projects)
    {
        var byName = new Dictionary<string, IndexResult>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            byName[Target(project.Project, project.Framework)] = project;
        }

        var names = new List<string>();
        foreach (var project in manifest.Projects)
        {
            names.Add(Target(project.Project, project.Framework));
        }

        names.Sort(StringComparer.Ordinal);
        foreach (var name in names)
        {
            IndexResult? current;
            if (!byName.TryGetValue(name, out current))
            {
                continue;
            }

            var published = string.Empty;
            foreach (var project in manifest.Projects)
            {
                if (string.Equals(Target(project.Project, project.Framework), name, StringComparison.Ordinal))
                {
                    published = project.Di;
                    break;
                }
            }

            if (!string.Equals(published, current!.DiFacts.Fingerprint, StringComparison.Ordinal))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// A project and the framework it was built for, as the mismatch is reported: a multi-targeted
    /// project is several maps, and the name of the project alone would name all of them.
    /// </summary>
    private static string Target(string project, string framework) =>
        framework.Length == 0 ? project : project + " (" + framework + ")";
}
