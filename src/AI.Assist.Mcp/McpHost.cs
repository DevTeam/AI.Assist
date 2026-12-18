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

    public McpHost(string root, ISessionStatusReader status, IStdErr stdErr)
    {
        // A protocol owns standard output: a single sentence printed there breaks the session, so the
        // server of this process is given no console at all and its own diagnostics go to stderr.
        var tools = new McpServerPrimitiveCollection<McpServerTool>
        {
            new SessionStatusTool(root, status).Create()
        };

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

/// <summary>Creates the server of a repository, over the reader of the graph it is given.</summary>
public sealed class McpHostFactory : IMcpHostFactory
{
    private readonly ISessionStatusReader _status;
    private readonly IStdErr _stdErr;

    public McpHostFactory(ISessionStatusReader status, IStdErr stdErr)
    {
        _status = status;
        _stdErr = stdErr;
    }

    public IMcpHost Create(string root) => new McpHost(root, _status, _stdErr);
}
