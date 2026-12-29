using System.Linq;
using System.Reflection;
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
        IStdErr stdErr, IMcpReplies replies)
    {
        // A protocol owns standard output: a single sentence printed there breaks the session, so the
        // server of this process is given no console at all and its own diagnostics go to stderr.
        var tools = new McpServerPrimitiveCollection<McpServerTool>
        {
            new SessionsTool(replies, sessions).Create(),
            new SessionStatusTool(replies, sessions, status).Create(),
            new SessionLoadTool(replies, sessions).Create()
        };

        foreach (var tool in new SymbolTools(replies, sessions).Create())
        {
            tools.Add(tool);
        }

        foreach (var tool in new SemanticTools(replies, sessions).Create())
        {
            tools.Add(tool);
        }

        foreach (var tool in new ChangeTools(replies, sessions).Create())
        {
            tools.Add(tool);
        }

        _server = McpServer.Create(
            new StdioServerTransport(ServerName),
            new McpServerOptions
            {
                ServerInfo = new Implementation { Name = ServerName, Version = Version() },
                ToolCollection = tools,
                Filters = new McpServerFilters
                {
                    Request = new McpRequestFilters
                    {
                        CallToolFilters = [next => async (context, token) =>
                        {
                            CallToolResult result;
                            try
                            {
                                result = await next(context, token).ConfigureAwait(false);
                            }
                            catch (System.Exception error) when (error is System.ArgumentException or System.Text.Json.JsonException
                                or ModelContextProtocol.McpException)
                            {
                                return replies.InvalidArguments(error.Message);
                            }
                            // Binding failures occur before the tool delegate can format its reply.
                            return result is { IsError: true, StructuredContent: null, Content: [TextContentBlock text] }
                                ? replies.InvalidArguments(text.Text is { Length: > 0 } message ? message : "Invalid arguments.")
                                : result;
                        }]
                    }
                }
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
        typeof(McpHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(item => item.Key == "McpVersion").Value ?? "0.0.0";
}
