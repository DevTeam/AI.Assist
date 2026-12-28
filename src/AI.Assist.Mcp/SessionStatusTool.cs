using System;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// What a session knows about a repository before it compiles anything.
/// </summary>
/// <remarks>
/// The result carries the level it was obtained at and the reason a caller can act on. A tool that
/// reported a fact without that would let a model believe an answer came from the code as it is now,
/// while it in fact came from the last build.
/// </remarks>
public sealed class SessionStatusTool
{
    /// <summary>
    /// Text read by a model rather than embedded into a page: the relaxed encoder keeps the response
    /// small, and a non-Latin path is not escaped six characters at a time.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IWorkspaceSessions _sessions;
    private readonly ISessionStatusReader _status;

    public SessionStatusTool(IWorkspaceSessions sessions, ISessionStatusReader status)
    {
        _sessions = sessions;
        _status = status;
    }

    public McpServerTool Create() => McpServerTool.Create(
        Status,
        new McpServerToolCreateOptions
        {
            Name = "session_status",
            Title = "Session status",
            Description =
                "Report the directory this session serves, the code maps the last build wrote into obj/ai/, "
                + "the snapshot in .ai/, and the tier the session can answer at with the reason it is not at a "
                + "higher one. Reads files only: it starts no compiler, no project evaluation and no restore, "
                + "so it is cheap to call before asking a question about the code. The parameter session names "
                + "the directory to report: pass the id sessions_list reports, or omit it when the server "
                + "serves one directory.",
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>The status as the structured content of a result, with the same text beside it.</summary>
    public CallToolResult Status(string? session = null) =>
        Answer(() =>
        {
            var lease = _sessions.ForQuery(session);
            var status = _status.Read(lease.Root);

            // The status reads files only, yet it is still an answer of this session: it names the
            // generation of the code the session holds and whether that code moved on since it was
            // compiled, exactly as every other answer does.
            status.DiscoveredProjects = lease.Session.Projects.ToArray();
            status.Generation = lease.Session.Generation;
            status.Stale = lease.Session.LoadedProjects.Any(project => project.IsStale());

            // The tier is the level this session can answer at right now, not only the level of the
            // files on disk: a loaded compilation raises it, and the reason says what would reach the
            // higher tier when one is still missing.
            if (lease.Session.LoadedProjects.Count > 0)
            {
                status.Projects = lease.Session.LoadedProjects.Select(project => new SessionProject
                {
                    Project = project.Project, Generation = project.Generation,
                    Framework = project.TargetFramework,
                    References = project.ProjectReferencePaths.ToArray(),
                    Files = project.Stamps.Keys.Count(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)),
                    Declarations = project.Declarations,
                    Role = project.Request?.Role ?? string.Empty
                }).ToArray();
                status.Tier = SessionTiers.Compilation;
                status.Code = lease.Session.LoadedProjects.Select(p => p.ChangeCode()).FirstOrDefault(code => code.Length > 0) ?? string.Empty;
                status.NextAction = status.Stale ? "session_load" : string.Empty;
                status.Reason = status.Stale
                    ? "Project inputs changed (" + status.Code + "). Call session_load for trusted projects."
                    : string.Empty;
            }
            else if (!lease.Session.MapFallback)
            {
                status.Tier = SessionTiers.Refused;
                status.Reason = (status.Reason.Length > 0 ? status.Reason + " " : string.Empty)
                                + "This server was started with --no-map-fallback, so it refuses instead of "
                                + "describing the map of the last build. Call session_load to compile a project.";
            }
            else
            {
                status.Reason = (status.Reason.Length > 0 ? status.Reason + " " : string.Empty)
                                + "No project of this session is loaded, so the answers come from the map of "
                                + "the last build. Call session_load to compile a project and answer from a "
                                + "compilation.";
            }

            return status;
        });

    private static CallToolResult Answer<T>(Func<T> answer)
    {
        try
        {
            var value = answer();
            var structured = JsonSerializer.SerializeToElement(value, Json);
            return new CallToolResult
            {
                StructuredContent = structured,
                Content = [new TextContentBlock { Text = structured.GetRawText() }],
                IsError = false
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // A name of a session that this server does not serve is an answer with the list of the ones
            // it does, so a client corrects its next call instead of guessing.
            var failure = JsonSerializer.SerializeToElement(new
            {
                tier = SessionTiers.Map,
                reason = exception.Message
            }, Json);

            return new CallToolResult
            {
                StructuredContent = failure,
                Content = [new TextContentBlock { Text = failure.GetRawText() }],
                IsError = true
            };
        }
    }
}
