using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// The server of one repository over stdio.
/// </summary>
/// <remarks>
/// The composition of this assembly is the object graph of the tool: the server is not created by a
/// host builder of its own, because a second container would be a second way to obtain a service of the
/// map. It receives what its constructor asks for and builds the collection the server publishes.
/// </remarks>
public sealed class McpHost : IMcpHost
{
    /// <summary>The name a client shows for this server.</summary>
    public const string ServerName = "ai-assist";

    private readonly McpServer _server;

    public McpHost(
        string root,
        ISessionStatusReader status,
        IWorkspaceSession session,
        ISymbolQuery symbols,
        IChangeQuery changes,
        IWriteAccess writes,
        IStdErr stdErr)
    {
        // A protocol owns standard output: a single sentence printed there breaks the session, so the
        // server of this process is given no console at all and its own diagnostics go to stderr.
        var tools = new McpServerPrimitiveCollection<McpServerTool>
        {
            new SessionStatusTool(root, status).Create(),
            new SessionLoadTool(session).Create()
        };

        foreach (var tool in new SymbolTools(symbols).Create())
        {
            tools.Add(tool);
        }

        foreach (var tool in new ChangeTools(changes, writes).Create())
        {
            tools.Add(tool);
        }

        _server = McpServer.Create(
            new StdioServerTransport(ServerName),
            new McpServerOptions
            {
                ServerInfo = new Implementation { Name = ServerName, Version = Version() },
                ToolCollection = tools
            });

        stdErr.Write("AI.Assist: MCP server of " + root + " is listening on stdio.");
    }

    public async Task<int> RunAsync()
    {
        await _server.RunAsync().ConfigureAwait(false);
        return 0;
    }

    private static string Version() =>
        typeof(McpHost).Assembly.GetName().Version?.ToString() ?? "0.0.0";
}

/// <summary>Creates the server of a repository, over the graph of the tool it is given.</summary>
public sealed class McpHostFactory : IMcpHostFactory
{
    private readonly Core.IServices _services;
    private readonly IProjectQuery _query;
    private readonly ISessionStatusReader _status;
    private readonly IWriteAccess _writes;
    private readonly IChangePlans _plans;
    private readonly IStdErr _stdErr;
    private readonly IResponseBudget _budget;

    public McpHostFactory(
        Core.IServices services,
        IProjectQuery query,
        ISessionStatusReader status,
        IWriteAccess writes,
        IChangePlans plans,
        IStdErr stdErr,
        IResponseBudget budget)
    {
        _services = services;
        _query = query;
        _status = status;
        _writes = writes;
        _plans = plans;
        _stdErr = stdErr;
        _budget = budget;
    }

    /// <summary>
    /// A session belongs to a directory, so it is created here and not by the composition: the root of
    /// a run is known when the command starts, not while the graph is composed. The query over
    /// declarations is built over that session for the same reason, and so is the one over changes.
    /// </summary>
    public IMcpHost Create(string root)
    {
        var session = new WorkspaceSession(root, _services, _query);

        // The index of the map is the floor of every answer: it costs a file read and it is what a
        // session can say before it compiles anything.
        var map = new MapIndex(root, _services);
        var symbols = new SymbolQuery(_services, session, map, _budget);
        var changes = new ChangeQuery(_services, session, symbols, _plans);
        return new McpHost(root, _status, session, symbols, changes, _writes, _stdErr);
    }
}
