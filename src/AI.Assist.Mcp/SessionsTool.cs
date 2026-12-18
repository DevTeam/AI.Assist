using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// The directories this server serves, the sessions it holds and the one a call that names none gets.
/// </summary>
/// <remarks>
/// This tool is the answer to "what may I ask about": a caller that has no session id starts here, and a
/// caller whose session was dropped by the cap of live sessions learns what the server serves instead of
/// reading an error about a name it cannot check. It reports the declared directories and not a listing
/// of the disk: the set of directories is a decision of the person who started the server.
/// </remarks>
public sealed class SessionsTool
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IWorkspaceSessions _sessions;

    public SessionsTool(IWorkspaceSessions sessions)
    {
        _sessions = sessions;
    }

    public McpServerTool Create() => McpServerTool.Create(
        List,
        new McpServerToolCreateOptions
        {
            Name = "sessions_list",
            Title = "List sessions",
            Description =
                "List the directories this server serves: the id to pass as session, the directory, whether a "
                + "tool may change it, whether a session is open on it and the projects the session holds. "
                + "The answer also names the session a call that omits the parameter gets, and the most "
                + "sessions the server keeps open at once; past that number the least recently used one is "
                + "dropped and opened again on its next call. A directory that is not in this list cannot be "
                + "asked about: the server serves the directories it was started with.",
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>What the server serves and what it holds.</summary>
    public CallToolResult List()
    {
        var described = _sessions.Describe();
        var structured = JsonSerializer.SerializeToElement(described, Json);
        return new CallToolResult
        {
            StructuredContent = structured,
            Content = [new TextContentBlock { Text = structured.GetRawText() }],
            IsError = false
        };
    }
}
