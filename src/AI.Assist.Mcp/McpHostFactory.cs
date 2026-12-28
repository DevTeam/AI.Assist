using AI.Assist.Core;

namespace AI.Assist.Mcp;

/// <summary>Creates the server of a run, over the graph of the tool it is given.</summary>
/// <remarks>
/// The plan of a run is owned by the store of sessions: the tools ask the store for the session of a
/// call and never hold a directory of their own. That is what lets one process serve several
/// repositories without any of them capturing its own list of tools.
/// </remarks>
public sealed class McpHostFactory : IMcpHostFactory
{
    private readonly IMcpReplies _replies;
    private readonly IServices _services;
    private readonly IProjectQuery _query;
    private readonly ISessionStatusReader _status;
    private readonly IStdErr _stdErr;
    private readonly IResponseBudget _budget;

    public McpHostFactory(
        IServices services,
        IProjectQuery query,
        ISessionStatusReader status,
        IStdErr stdErr,
        IResponseBudget budget, IMcpReplies replies)
    {
        _services = services;
        _query = query;
        _status = status;
        _stdErr = stdErr;
        _budget = budget;
        _replies = replies;
    }

    public IMcpHost Create(SessionPlan plan)
    {
        // The store is created here and not by the composition: the directories of a run are known when
        // the command starts, and a session opened for one of them holds a compilation that belongs to
        // that directory alone.
        var sessions = new WorkspaceSessions(plan, _services, _query, _budget, _stdErr);
        return new McpHost(sessions, _status, _stdErr, _replies);
    }
}
