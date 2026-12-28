using System;
using System.Collections.Generic;
using System.Globalization;
using AI.Assist.Core;

namespace AI.Assist.Mcp;

/// <summary>
/// One open session: the directory it serves, the right of a tool to change a file of it, and the
/// questions a caller can ask about the code of that directory.
/// </summary>
/// <remarks>
/// The objects here belong to one directory and are never shared with another session: the compilations,
/// the index built from them and the plans of changes of one repository describe that repository only.
/// That is why they are created together and dropped together.
/// </remarks>
public sealed class SessionLease
{
    private readonly ChangePlans _plans;

    internal SessionLease(
        SessionRoot root,
        WorkspaceSession session,
        SymbolQuery symbols,
        RoslynQuery semantic,
        ChangeQuery changes,
        ChangePlans plans)
    {
        Id = root.Id;
        Root = root.Root;
        MayWrite = root.MayWrite;
        Session = session;
        Symbols = symbols;
        Semantic = semantic;
        Changes = changes;
        _plans = plans;
    }

    /// <summary>The short name a client passes as <c>session</c>.</summary>
    public string Id { get; }

    /// <summary>The directory this session serves, canonical.</summary>
    public string Root { get; }

    /// <summary>True when the command line allowed this directory to be changed.</summary>
    public bool MayWrite { get; }

    public IWorkspaceSession Session { get; }

    public ISymbolQuery Symbols { get; }

    /// <summary>The questions only a bound compilation answers: a binding, a type, a check of unwritten text.</summary>
    public IRoslynQuery Semantic { get; }

    public IChangeQuery Changes { get; }

    /// <summary>
    /// The number of plans this session holds. A bounded count is what a caller sees of the store of the
    /// session, which is otherwise the private business of the tool that made a plan.
    /// </summary>
    public int Plans => _plans.Count;
}

/// <summary>What the server can serve, and what it serves right now.</summary>
public sealed class SessionsResult
{
    /// <summary>The most sessions that can hold a session at once, as the command line decided.</summary>
    public int MaxSessions { get; set; }

    /// <summary>
    /// True when a question the loaded compilations cannot answer may be answered from the map of the last
    /// build. A server started with <c>--no-map-fallback</c> reports <c>false</c> here, so a caller learns
    /// the mode from the tool that answers what it may ask about.
    /// </summary>
    public bool MapFallback { get; set; }

    /// <summary>
    /// The session a request that names none gets, or an empty string when the server serves several and
    /// a caller has to say which.
    /// </summary>
    public string DefaultSession { get; set; } = string.Empty;

    public SessionDescription[] Sessions { get; set; } = Array.Empty<SessionDescription>();
}

/// <summary>One directory of the plan, whether or not a session was opened on it yet.</summary>
public sealed class SessionDescription
{
    public string Id { get; set; } = string.Empty;

    public string Root { get; set; } = string.Empty;

    /// <summary>True when a tool of this session may change a file of the directory.</summary>
    public bool MayWrite { get; set; }

    /// <summary>True once a session was opened on this directory and has not been dropped.</summary>
    public bool Open { get; set; }

    /// <summary>The projects the directory holds, when a session is open on it.</summary>
    public string[] Projects { get; set; } = Array.Empty<string>();

    /// <summary>The projects whose compilation this session holds.</summary>
    public string[] Loaded { get; set; } = Array.Empty<string>();

    /// <summary>The generation of the session, or 0 when nothing is open.</summary>
    public int Generation { get; set; }
}

/// <summary>
/// The sessions of this server: one per directory the command line named, opened when a tool first asks
/// about it and dropped, least recently used first, when too many hold a compilation.
/// </summary>
/// <remarks>
/// A session of a directory is created once and then reused, because a compilation is what makes a
/// session expensive and a caller that asks two questions about one directory should pay for it once.
/// The store is guarded by a lock and not by a hint of the container: the composition of this server is
/// thread safe, and two requests may ask about two directories at the same time.
/// </remarks>
public interface IWorkspaceSessions
{
    /// <summary>The directories and the cap of live sessions, as the command line decided.</summary>
    SessionPlan Plan { get; }

    /// <summary>
    /// The session of an identifier, or the only session when no identifier is given. An identifier that
    /// is not a directory of this server, and a request that names none while the server serves several,
    /// are answered with the list of what it can serve instead of a guess.
    /// </summary>
    SessionLease Get(string? id);

    SessionLease ForQuery(string? id)
    {
        var lease = Get(id);
        lease.Session.RefreshSources();
        return lease;
    }

    /// <summary>What the server can serve, with the state of every session it holds.</summary>
    SessionsResult Describe();
}

/// <summary>The sessions of one server process.</summary>
public sealed class WorkspaceSessions : IWorkspaceSessions
{
    private readonly IServices _services;
    private readonly IProjectQuery _query;
    private readonly IResponseBudget _budget;
    private readonly IStdErr _stdErr;
    private readonly object _gate = new();

    /// <summary>The open sessions, least recently used first, so the head of the list is what to drop.</summary>
    private readonly List<SessionLease> _open = new();

    public WorkspaceSessions(
        SessionPlan plan,
        IServices services,
        IProjectQuery query,
        IResponseBudget budget,
        IStdErr stdErr)
    {
        Plan = plan;
        _services = services;
        _query = query;
        _budget = budget;
        _stdErr = stdErr;
    }

    public SessionPlan Plan { get; }

    public SessionLease Get(string? id)
    {
        var declared = Declare(id);
        lock (_gate)
        {
            for (var i = 0; i < _open.Count; i++)
            {
                if (!string.Equals(_open[i].Id, declared.Id, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // The order of the list is the order of use: a session that answered a question is the
                // last one to drop, so the cap of live sessions costs the caller the least.
                var used = _open[i];
                if (i < _open.Count - 1)
                {
                    _open.RemoveAt(i);
                    _open.Add(used);
                }

                return used;
            }

            var opened = Open(declared);
            _open.Add(opened);
            Evict();
            return opened;
        }
    }

    public SessionsResult Describe()
    {
        var result = new SessionsResult
        {
            MaxSessions = Plan.MaxSessions,
            MapFallback = Plan.MapFallback,
            DefaultSession = Plan.DefaultId ?? string.Empty
        };

        var descriptions = new List<SessionDescription>();
        foreach (var root in Plan.Roots)
        {
            var description = new SessionDescription
            {
                Id = root.Id,
                Root = root.Root,
                MayWrite = root.MayWrite
            };

            lock (_gate)
            {
                foreach (var open in _open)
                {
                    if (!string.Equals(open.Id, root.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    description.Open = true;
                    var projects = new List<string>();
                    foreach (var project in open.Session.Projects)
                    {
                        projects.Add(project);
                    }

                    description.Projects = projects.ToArray();
                    var loaded = new List<string>();
                    foreach (var project in open.Session.LoadedProjects)
                    {
                        loaded.Add(project.Project);
                    }

                    description.Loaded = loaded.ToArray();
                    description.Generation = open.Session.Generation;
                    break;
                }
            }

            descriptions.Add(description);
        }

        result.Sessions = descriptions.ToArray();
        return result;
    }

    /// <summary>
    /// The directory a request names, or the only one the server serves. A refusal names every session it
    /// could serve, because a client that learns the list corrects its next call instead of guessing.
    /// </summary>
    private SessionRoot Declare(string? id)
    {
        var roots = Plan.Roots;
        if (string.IsNullOrWhiteSpace(id))
        {
            if (Plan.DefaultId is { } single)
            {
                foreach (var root in roots)
                {
                    if (string.Equals(root.Id, single, StringComparison.OrdinalIgnoreCase))
                    {
                        return root;
                    }
                }
            }

            throw new SessionSelectionException(
                "This server serves " + roots.Count.ToString(CultureInfo.InvariantCulture)
                + " sessions, so a call has to name one with the parameter session. It can serve "
                + Names() + ". Call sessions_list to see them with their state.");
        }

        var asked = id.Trim();
        foreach (var root in roots)
        {
            if (string.Equals(root.Id, asked, StringComparison.OrdinalIgnoreCase)
                || string.Equals(root.Root, asked, StringComparison.OrdinalIgnoreCase))
            {
                return root;
            }
        }

        throw new SessionSelectionException(
            "No session '" + asked + "' is served by this server. It can serve " + Names()
            + ". Only a session declared when the server was started exists: a session is never opened on a "
            + "directory a request names by itself, because the right to read and write a directory is a "
            + "decision of the person who started the server.");
    }

    /// <summary>The sessions of the plan, for a message that tells a caller what it may ask for.</summary>
    private string Names()
    {
        var names = new List<string>();
        foreach (var root in Plan.Roots)
        {
            names.Add(root.Id + " (" + root.Root + (root.MayWrite ? ", read-write" : ", read-only") + ")");
        }

        return string.Join("; ", names);
    }

    /// <summary>
    /// Opens a session on a directory. The objects belong to one directory and are created together: the
    /// index of the map, the query over the compilation the session holds, the plans of changes of this
    /// session and the session itself.
    /// </summary>
    private SessionLease Open(SessionRoot root)
    {
        var session = new WorkspaceSession(root.Root, _services, _query, Plan.MapFallback);

        // The plans of changes belong to one directory: a plan made from the code of one session must
        // not be applied by the tool of another, even when both were started by the same command.
        var plans = new ChangePlans();
        var map = new MapIndex(root.Root, _services);

        // One cache of semantic models for both queries of the session: an outline and the symbol_at that
        // follows it ask about the same tree, and a binding of it is the cost a second call must not pay
        // again. A reload builds new compilations, which is what makes the key of an entry unreachable.
        var models = new SemanticModels();
        var symbols = new SymbolQuery(_services, session, map, _budget, models);
        var semantic = new RoslynQuery(_services, session, symbols, _budget, models);
        var changes = new ChangeQuery(_services, session, symbols, plans);

        _stdErr.Write("AI.Assist: opened the session " + root.Id + " for " + root.Root + ".");

        return new SessionLease(root, session, symbols, semantic, changes, plans);
    }

    /// <summary>
    /// Drops the least recently used sessions beyond the cap. Dropping one costs its compilations, which
    /// is the reason the cap exists: a server lives as long as its client, and a client that walks a
    /// directory tree would otherwise keep every compilation it ever asked for.
    /// </summary>
    private void Evict()
    {
        while (_open.Count > Plan.MaxSessions)
        {
            var dropped = _open[0];
            _open.RemoveAt(0);
            _stdErr.Write(
                "AI.Assist: dropped the session " + dropped.Id + " for " + dropped.Root
                + " to keep at most " + Plan.MaxSessions.ToString(CultureInfo.InvariantCulture)
                + " sessions; call it again and it is opened from scratch.");
        }
    }
}

internal sealed class SessionSelectionException(string message) : InvalidOperationException(message);
