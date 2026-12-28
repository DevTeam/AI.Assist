using System;
using System.Threading;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// Loads the compilation of one project, or of every project of the directory, so the session can
/// answer from bound code instead of from the map of the last build.
/// </summary>
/// <remarks>
/// The tool is explicitly not read-only in its cost: it is the expensive call of the server. It writes
/// no file, though, which is why it keeps <c>Destructive=false</c> while the description says what it
/// pays for.
/// </remarks>
public sealed class SessionLoadTool
{
    private readonly IMcpReplies _replies;

    private readonly IWorkspaceSessions _sessions;

    public SessionLoadTool(IMcpReplies replies, IWorkspaceSessions sessions)
    {
        _replies = replies;
        _sessions = sessions;
    }

    public McpServerTool Create() => McpServerTool.Create(
        Load,
        new McpServerToolCreateOptions
        {
            Name = "session_load",
            Title = "Load a compilation",
            Description =
                "Build the compilation of one project of this session, or of every project when no name is "
                + "given, and report how many declarations each of them binds. This is the expensive call: it "
                + "asks the installed SDK how the project is compiled, which takes seconds per project. A "
                + "cached project is reused unless inputs changed or forceReload is true. Pass a relative .sln or .slnx path to select a solution. The answer names the tier "
                + "it reached and, when a project did not load, the reason a caller can act on. It writes no "
                + "file of the repository. The parameter session names the directory to load: pass the id "
                + "sessions_list reports, or omit it when the server serves one directory.",
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>Loads one project by name or file name, or everything when <paramref name="project"/> is absent.</summary>
    public CallToolResult Load(
        string? project = null,
        string? session = null,
        CancellationToken cancellationToken = default, bool forceReload = false) =>
        _replies.Answer(() => _sessions.Get(session).Session.Load(project, cancellationToken, forceReload));
}
