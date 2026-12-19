using System;
using System.Collections.Generic;
using System.IO;

namespace AI.Assist.Mcp;

/// <summary>
/// One directory the server may serve with a session, and whether a tool of that session may change a
/// file of it.
/// </summary>
/// <remarks>
/// The permission belongs to the declaration the person made on the command line and not to a request
/// of a client: a session named by an argument carries the right it was opened with, so a model cannot
/// widen it by naming another directory. That is the same rule <c>--allow-writes</c> followed when a
/// server served one repository.
/// </remarks>
public sealed class SessionRoot
{
    public SessionRoot(string id, string root, bool mayWrite)
    {
        Id = id;
        Root = root;
        MayWrite = mayWrite;
    }

    /// <summary>The short name a client passes as <c>session</c>: the name of the directory.</summary>
    public string Id { get; }

    /// <summary>The directory, as the repository locator resolved it on the command line.</summary>
    public string Root { get; }

    /// <summary>True when the person who started the server allowed this directory to be changed.</summary>
    public bool MayWrite { get; }
}

/// <summary>
/// The directories a server was started with, the cap of live sessions and the session a caller that
/// names none gets.
/// </summary>
/// <remarks>
/// A plan is a value of the run. It is built once by the command line, and every tool reads it through
/// the store: the set of directories and the right of each of them are a decision of the person, never a
/// setting a client can send.
/// </remarks>
public sealed class SessionPlan
{
    /// <summary>
    /// How many sessions may hold a compilation at once. A compilation of one project costs tens of
    /// megabytes, and a server that lives as long as an editor session would keep every directory it was
    /// ever asked about; the oldest idle one is dropped instead.
    /// </summary>
    public const int DefaultMaxSessions = 32;

    public SessionPlan(IReadOnlyList<SessionRoot> roots, int maxSessions, bool mapFallback = true)
    {
        if (roots.Count == 0)
        {
            throw new ArgumentException("A session plan needs at least one directory.");
        }

        Roots = roots;
        MaxSessions = maxSessions < 1 ? DefaultMaxSessions : maxSessions;
        MapFallback = mapFallback;
    }

    public IReadOnlyList<SessionRoot> Roots { get; }

    /// <summary>How many sessions hold a session at once; the least recently used one is dropped above it.</summary>
    public int MaxSessions { get; }

    /// <summary>
    /// True when a question that the loaded compilations cannot answer may be answered from the map the
    /// last build wrote. A person who started the server with <c>--no-map-fallback</c> turns it off, and
    /// then an answer says that it is refused instead of describing older code as if it were current.
    /// </summary>
    public bool MapFallback { get; }

    /// <summary>
    /// The session of a request that names none: the only one, or nothing when the server serves several
    /// and a caller has to say which.
    /// </summary>
    public string? DefaultId => Roots.Count == 1 ? Roots[0].Id : null;

    /// <summary>A plan of one directory, which is what a server started for one repository used to be.</summary>
    public static SessionPlan Single(string root, bool mayWrite, bool mapFallback = true) =>
        new([new SessionRoot(Name(root), root, mayWrite)], DefaultMaxSessions, mapFallback);

    /// <summary>
    /// The plan of the directories a command line named. The order is the order they were given in, the
    /// id of a directory is its own name, and a repeated directory is one entry whose permission is the
    /// wider of the two: naming a directory twice cannot deny it a right it was given.
    /// </summary>
    public static SessionPlan Of(IReadOnlyList<(string Root, bool MayWrite)> roots, int maxSessions, bool mapFallback = true)
    {
        var ordered = new List<SessionRoot>();
        foreach (var (root, mayWrite) in roots)
        {
            var existing = -1;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (string.Equals(ordered[i].Root, root, StringComparison.OrdinalIgnoreCase))
                {
                    existing = i;
                    break;
                }
            }

            if (existing >= 0)
            {
                if (mayWrite && !ordered[existing].MayWrite)
                {
                    ordered[existing] = new SessionRoot(ordered[existing].Id, root, true);
                }

                continue;
            }

            ordered.Add(new SessionRoot(Unique(ordered, Name(root)), root, mayWrite));
        }

        return new SessionPlan(ordered, maxSessions, mapFallback);
    }

    /// <summary>The name of a directory, which is the id a caller passes and reads in an answer.</summary>
    private static string Name(string root)
    {
        var name = new DirectoryInfo(root).Name;
        return name.Length == 0 ? Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) : name;
    }

    /// <summary>A name no other entry of the plan holds, so two directories of one name stay apart.</summary>
    private static string Unique(List<SessionRoot> taken, string name)
    {
        var candidate = name;
        var suffix = 2;
        while (Contains(taken, candidate))
        {
            candidate = name + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            suffix++;
        }

        if (candidate.Length == 0)
        {
            return "root";
        }

        return candidate;
    }

    private static bool Contains(List<SessionRoot> taken, string id)
    {
        foreach (var entry in taken)
        {
            if (string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
