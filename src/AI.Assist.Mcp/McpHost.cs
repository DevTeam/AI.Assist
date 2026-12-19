using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// The server of one process over stdio: the directories the command line declared, the tools that ask
/// about them, and the sessions it keeps open.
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
        IWorkspaceSessions sessions,
        ISessionStatusReader status,
        IStdErr stdErr)
    {
        // A protocol owns standard output: a single sentence printed there breaks the session, so the
        // server of this process is given no console at all and its own diagnostics go to stderr.
        var tools = new McpServerPrimitiveCollection<McpServerTool>
        {
            new SessionsTool(sessions).Create(),
            new SessionStatusTool(sessions, status).Create(),
            new SessionLoadTool(sessions).Create()
        };

        foreach (var tool in new SymbolTools(sessions).Create())
        {
            tools.Add(tool);
        }

        foreach (var tool in new SemanticTools(sessions).Create())
        {
            tools.Add(tool);
        }

        foreach (var tool in new ChangeTools(sessions).Create())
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

        var plan = sessions.Plan;
        foreach (var root in plan.Roots)
        {
            stdErr.Write(
                "AI.Assist: session " + root.Id + " serves " + root.Root
                + (root.MayWrite ? " read-write." : " read-only."));
        }

        stdErr.Write(
            "AI.Assist: MCP server of " + plan.Roots.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " session(s) is listening on stdio, at most " + plan.MaxSessions.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " open at once.");
    }

    public async Task<int> RunAsync()
    {
        await _server.RunAsync().ConfigureAwait(false);
        return 0;
    }

    private static string Version() =>
        typeof(McpHost).Assembly.GetName().Version?.ToString() ?? "0.0.0";
}
