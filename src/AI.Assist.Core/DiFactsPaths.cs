using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Where the facts of a project may be. One place answers the question, so the provider that reads the
/// facts and the fingerprint that decides whether a map is up to date cannot disagree about the file:
/// a build that changed only the graph must rebuild the map just as a build that changed a source does.
/// </summary>
public static class DiFactsPaths
{
    /// <summary>The candidates of a project in the order they are tried; a missing one is simply absent.</summary>
    public static List<string> Candidates(IndexRequest request, IMapPaths paths) =>
        Candidates(request, paths, request.FactsPath);

    /// <summary>
    /// The candidates when the caller passes the path explicitly, so the path of the request is not the
    /// only one an overload of the provider can read from.
    /// </summary>
    public static List<string> Candidates(IndexRequest request, IMapPaths paths, string factsPath)
    {
        var result = new List<string>(3);

        // The path MSBuild published comes first and is not a guess: a container generator outside this
        // package writes exactly there, and the layout below may differ from what the build uses. When
        // it is set, the work directory is not an input candidate: the map copies the accepted facts
        // into that directory, so a copy left there by an earlier build would be read back as a
        // statement of the container after the container's own file was refused or removed.
        var published = !string.IsNullOrEmpty(factsPath);
        if (published)
        {
            result.Add(paths.Canonicalize(factsPath));
        }

        var projectFile = paths.ToFull(request.BaseDirectory, request.ProjectPath);
        var projectDirectory = paths.DirectoryOf(projectFile);
        if (projectDirectory.Length == 0)
        {
            return result;
        }

        if (!published)
        {
            // The fallback a container generator uses without the published path: obj/ai/<Project>
            // or obj/ai/<Project>/<framework>, which is the work directory of the default layout.
            var workDirectory = WorkDirectory(request, projectDirectory, paths);
            var inWorkDirectory = paths.Combine(workDirectory, IDiFactsSchema.FileName);
            Add(result, inWorkDirectory);
        }

        var generated = paths.Combine(paths.Combine(projectDirectory, IMapSchema.WorkDirectory), IDiFactsSchema.FileName);
        Add(result, generated);

        return result;
    }

    private static void Add(List<string> candidates, string candidate)
    {
        foreach (var known in candidates)
        {
            if (string.Equals(known, candidate, System.StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        candidates.Add(candidate);
    }

    /// <summary>
    /// The work directory of a project, derived the way the build passes it: the intermediate directory
    /// of the project plus <c>ai/&lt;Project&gt;/&lt;framework&gt;</c>. Without an intermediate directory
    /// the documented default <c>obj/ai/&lt;Project&gt;</c> is used.
    /// </summary>
    public static string WorkDirectory(IndexRequest request, string projectDirectory, IMapPaths paths)
    {
        var intermediate = request.IntermediateDirectory;
        if (intermediate.Length == 0)
        {
            intermediate = paths.Combine(projectDirectory, "obj");
        }

        var project = paths.Combine(paths.Combine(intermediate, "ai"), paths.Sanitize(request.ProjectName));
        return request.Framework.Length == 0 ? project : paths.Combine(project, paths.Sanitize(request.Framework));
    }
}
