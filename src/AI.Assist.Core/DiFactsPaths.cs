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
    public static List<string> Candidates(IndexRequest request, IMapPaths paths)
    {
        var result = new List<string>(2);
        var projectFile = paths.ToFull(request.BaseDirectory, request.ProjectPath);
        var projectDirectory = paths.DirectoryOf(projectFile);
        if (projectDirectory.Length == 0)
        {
            return result;
        }

        var workDirectory = WorkDirectory(request, projectDirectory, paths);
        var inWorkDirectory = paths.Combine(workDirectory, DiFactsSchema.FileName);
        result.Add(inWorkDirectory);

        var generated = paths.Combine(paths.Combine(projectDirectory, IMapSchema.WorkDirectory), DiFactsSchema.FileName);
        if (!string.Equals(generated, inWorkDirectory, System.StringComparison.OrdinalIgnoreCase))
        {
            result.Add(generated);
        }

        return result;
    }

    /// <summary>
    /// The work directory of a project, derived the way the build passes it: the intermediate directory
    /// of the project plus <c>ai/&lt;Project&gt;</c>. Without an intermediate directory the documented
    /// default <c>obj/ai/&lt;Project&gt;</c> is used.
    /// </summary>
    public static string WorkDirectory(IndexRequest request, string projectDirectory, IMapPaths paths)
    {
        var intermediate = request.IntermediateDirectory;
        if (intermediate.Length == 0)
        {
            intermediate = paths.Combine(projectDirectory, "obj");
        }

        return paths.Combine(paths.Combine(intermediate, "ai"), paths.Sanitize(request.ProjectName));
    }
}
