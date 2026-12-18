using System;
using System.Collections.Generic;
using AI.Assist.Core;

namespace AI.Assist.Mcp;

/// <summary>
/// The status of a session, read from the files a build wrote. Every dependency arrives through the
/// constructor, so a test drives the reader with a repository of a temporary directory and no process.
/// </summary>
public sealed class SessionStatusReader : ISessionStatusReader
{
    private const int ShortFingerprint = 12;

    private readonly IServices _services;

    public SessionStatusReader(IServices services)
    {
        _services = services;
    }

    public SessionStatus Read(string root)
    {
        var status = new SessionStatus
        {
            Root = _services.Paths.Canonicalize(root),
            Tier = SessionTiers.Map
        };

        var projects = new List<SessionProject>();
        foreach (var directory in _services.MapWriter.EnumerateWorkDirectories(status.Root))
        {
            var index = _services.MapWriter.Read(directory);
            if (string.IsNullOrEmpty(index.Project))
            {
                continue;
            }

            projects.Add(new SessionProject
            {
                Project = index.Project,
                Framework = index.Framework,
                Role = index.Role,
                Files = index.Files.Count,
                Declarations = index.Symbols.Count,
                Fingerprint = Short(index.Fingerprint)
            });
        }

        status.Projects = projects.ToArray();

        var manifest = _services.SnapshotWriter.Read(status.Root);
        if (manifest != null)
        {
            status.Snapshot = new SessionSnapshot
            {
                Revision = manifest.Revision,
                Projects = manifest.Projects.Length,
                MapChars = manifest.MapChars
            };
        }

        // The status never guesses: a session that can only read a map says so, and names the reason a
        // caller can act on. An empty reason means the session is at the level it reports.
        if (projects.Count == 0)
        {
            status.Reason = manifest == null
                ? "No map was found. Run a build to write obj/ai/, or dotnet ai-assist publish for the snapshot."
                : "The snapshot exists but the last build left no work directory, so the map of the current code is unknown.";
        }

        return status;
    }

    private static string Short(string value) =>
        value.Length <= ShortFingerprint ? value : value.Substring(0, ShortFingerprint);
}
