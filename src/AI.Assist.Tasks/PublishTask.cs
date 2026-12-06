using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace AI.Assist.Tasks;

/// <summary>
/// Merges every work directory of a repository into the committed snapshot in <c>.ai/</c>. It is the
/// same work as <c>dotnet ai-assist publish</c>, available to a build: a repository that wants the
/// snapshot refreshed after every build sets <c>AI_AssistPublishOnBuild</c> to true.
/// </summary>
public sealed class PublishTask : Task
{
    [Required]
    public string RepositoryRoot { get; set; } = string.Empty;

    public string Revision { get; set; } = string.Empty;

    public string GeneratorVersion { get; set; } = string.Empty;

    public int Budget { get; set; } = MapSchema.MapBudget;

    [Output]
    public string SnapshotDirectory { get; private set; } = string.Empty;

    public override bool Execute()
    {
        try
        {
            var projects = new List<IndexResult>();
            foreach (var directory in MapWriter.EnumerateWorkDirectories(RepositoryRoot))
            {
                var index = MapWriter.Read(directory);
                if (!string.IsNullOrEmpty(index.Project))
                {
                    projects.Add(index);
                }
            }

            if (projects.Count == 0)
            {
                Log.LogMessage(MessageImportance.Low, "AI.Assist: no work directories to publish yet");
                return true;
            }

            var map = new SolutionAggregator().Aggregate(projects, Revision);
            foreach (var diagnostic in map.Diagnostics)
            {
                Log.LogMessage(MessageImportance.Low, "AI.Assist: {0}", diagnostic);
            }

            var version = string.IsNullOrEmpty(GeneratorVersion) ? "0.0.0" : GeneratorVersion;
            var manifest = new SnapshotWriter().Write(RepositoryRoot, map, version, Budget);
            SnapshotDirectory = Path.Combine(RepositoryRoot, MapSchema.SnapshotDirectory);

            var block = Block();
            if (!string.IsNullOrEmpty(block))
            {
                SnapshotWriter.WriteBlock(RepositoryRoot, block!);
            }

            Log.LogMessage(
                MessageImportance.Normal,
                "AI.Assist: published {0} projects and {1} characters of {2}",
                manifest.Projects.Length,
                manifest.MapChars,
                MapSchema.MapFileName);

            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
        {
            // Another project of the same solution may be publishing right now. The snapshot stays as
            // it is and the next build writes it again.
            Log.LogMessage(MessageImportance.Low, "AI.Assist: snapshot skipped, it is busy: {0}", exception.Message);
            return true;
        }
        catch (Exception exception)
        {
            Log.LogError("AI.Assist: publishing the snapshot failed: {0}", exception.Message);
            return false;
        }
    }

    /// <summary>
    /// The instruction block of the repository: the embedded copy when the task is packed, otherwise
    /// nothing, because a repository build has the file next to its sources.
    /// </summary>
    private static string? Block()
    {
        var assembly = typeof(PublishTask).Assembly;
        using var stream = assembly.GetManifestResourceStream("ai-assist/AGENTS.md");
        if (stream == null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
