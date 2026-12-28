using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>The tools that answer questions about declarations of the code a session loaded.</summary>
/// <remarks>
/// One class rather than three, because the three tools share one answer shape and one set of limits:
/// an id, a signature and a span always mean the same thing, whichever of them produced it. Every tool
/// names the session it asks, because one server serves the directories the command line declared and a
/// caller may have several of them open at once.
/// </remarks>
public sealed class SymbolTools
{
    /// <summary>
    /// How many records one answer carries. A search over a large solution matches hundreds of names,
    /// and an answer that returned all of them would spend the context of a client on a list it cannot
    /// read. The answer says when it was cut, so a caller narrows the query instead of guessing.
    /// </summary>
    private const int DefaultLimit = 50;

    private const int MaxLimit = 200;

    /// <summary>
    /// What the description of every tool of this class says about <c>session</c>. It is one sentence and
    /// not a paragraph per tool: a caller learns the rule once, and the rule is the same for all of them.
    /// </summary>
    private const string SessionHelp =
        " The parameter session names the directory to ask about: pass the id sessions_list reports, or omit "
        + "it when the server serves one directory.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IWorkspaceSessions _sessions;

    public SymbolTools(IWorkspaceSessions sessions)
    {
        _sessions = sessions;
    }

    public McpServerTool[] Create() =>
        [FindTool(), GetTool(), AtTool(), OutlineTool(), ReferencesTool(), HierarchyTool(), DiagnosticsTool(), ImpactTool()];

    private McpServerTool FindTool() => McpServerTool.Create(
        Find,
        new McpServerToolCreateOptions
        {
            Name = "find_symbol",
            Title = "Find symbols",
            Description =
                "Find declarations by name, by documentation id or by a fragment of a signature, across the "
                + "projects this session has loaded. Returns an id, a one-line signature, the file and the span "
                + "of each match, in ordinal order of the id, and says when the answer was cut. When it was cut, "
                + "pass nextCursor back as cursor to continue after the last record you received. Set "
                + "inDocumentation to search the comments of the declarations as well, which is how a type is "
                + "found by what it is for rather than by its name. It loads no project: call session_load first."
                + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool GetTool() => McpServerTool.Create(
        Get,
        new McpServerToolCreateOptions
        {
            Name = "get_symbol",
            Title = "Describe a declaration",
            Description =
                "Describe one declaration by its documentation id: kind, signature, accessibility, file, span, "
                + "locations[] with file and span for each partial declaration (file is the primary location) and the description its comment renders to. The id, the "
                + "signature and the span are the ones a line of the published map carries." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>Adds the declarations of a file.</summary>
    private McpServerTool OutlineTool() => McpServerTool.Create(
        Outline,
        new McpServerToolCreateOptions
        {
            Name = "outline",
            Title = "Outline of a file",
            Description =
                "List the declarations of one file in the order they are written: a type, its members and "
                + "the members of a nested type, each with its documentation id, its kind, its signature, its "
                + "span, how deeply it nests and the type that contains it. A caller that is about to open a "
                + "file starts here instead of reading it whole. The file is named relative to the root of the "
                + "session. When it was cut, pass nextCursor back as cursor to continue after the last record "
                + "you received." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool ReferencesTool() => McpServerTool.Create(
        References,
        new McpServerToolCreateOptions
        {
            Name = "find_references",
            Title = "Find references",
            Description =
                "Find the places a declaration is used, across the projects this session loaded. Each use "
                + "carries the file, the line and column, the declaration it sits in and the text of its line. "
                + "When it was cut, pass nextCursor back as cursor to continue after the last record you received. "
                + "When the declaration belongs to no loaded project the answer says its uses are unknown "
                + "rather than reporting none." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>Adds the declaration at a position of a file.</summary>
    private McpServerTool AtTool() => McpServerTool.Create(
        At,
        new McpServerToolCreateOptions
        {
            Name = "symbol_at",
            Title = "Declaration at a position",
            Description =
                "For locals and parameters use the returned session-scoped id with get_symbol or rename_preview. Use resolve_at for calls. Describe the declaration at a file, line and column, all 1-based: the member under that "
                + "position and the member that contains it, each with its documentation id, its signature "
                + "and its span. A caller that has a caret and no id starts here. The line and the column "
                + "address the code as this session compiled it; when a file changed since then the answer "
                + "carries stale and names session_load." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>Declarations matching a query.</summary>
    public CallToolResult Find(
        string query,
        int limit = DefaultLimit,
        string? cursor = null,
        string? session = null,
        bool inDocumentation = false,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Symbols.Find(query, Limit(limit), cursor, inDocumentation,
                cancellationToken));

    private McpServerTool HierarchyTool() => McpServerTool.Create(
        Hierarchy,
        new McpServerToolCreateOptions
        {
            Name = "type_hierarchy",
            Title = "Type hierarchy",
            Description =
                "Describe the family of a type by its documentation id: the chain of base types it extends, "
                + "the interfaces it implements, and the types of the loaded projects that extend or implement "
                + "it. Each entry carries an id, a signature and the first sentence of the comment when the type "
                + "is declared in this repository, and a file and a span when it belongs to this repository. The "
                + "list of derived types is paginated: pass nextCursor back as cursor to "
                + "continue after the last record you received." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    /// <summary>The problems the compiler reports.</summary>
    public CallToolResult Diagnostics(
        string? project = null,
        int limit = DefaultLimit,
        string? cursor = null,
        string? severity = null,
        string? id = null,
        string? file = null,
        string? session = null,
        CancellationToken cancellationToken = default, bool includeGenerated = true) =>
        Answer(() =>
            _sessions.ForQuery(session).Symbols.Diagnostics(project, Limit(limit), cursor, severity, id, file,
                cancellationToken, includeGenerated));

    /// <summary>What a change to one declaration reaches.</summary>
    public CallToolResult Impact(
        string id,
        int limit = DefaultLimit,
        string? cursor = null,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Symbols.Impact(id, Limit(limit), cursor, cancellationToken));

    /// <summary>The declarations of one file, in the order they are written.</summary>
    public CallToolResult Outline(
        string file,
        int limit = DefaultLimit,
        string? cursor = null,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Symbols.Outline(file, Limit(limit), cursor, cancellationToken));

    /// <summary>The card of one declaration, with the provenance of the answer.</summary>
    public CallToolResult Get(string id, string? session = null, CancellationToken cancellationToken = default) =>
        // The card itself carries the tier and the reason of an unknown id: a server started with
        // --no-map-fallback refuses with tier refused, and throwing it away here would report map instead.
        Answer(() => _sessions.ForQuery(session).Symbols.Get(id, cancellationToken));

    /// <summary>The declaration at a position of a file.</summary>
    public CallToolResult At(
        string file,
        int line,
        int column,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Symbols.At(file, line, column, cancellationToken));

    /// <summary>The uses of one declaration.</summary>
    public CallToolResult References(
        string id,
        int limit = DefaultLimit,
        string? cursor = null,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Symbols.References(id, Limit(limit), cursor, cancellationToken));

    /// <summary>The family of one type.</summary>
    public CallToolResult Hierarchy(
        string id,
        int limit = DefaultLimit,
        string? cursor = null,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Symbols.Hierarchy(id, Limit(limit), cursor, cancellationToken));

    private static int Limit(int limit) => limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);

    private McpServerTool ImpactTool() => McpServerTool.Create(
        Impact,
        new McpServerToolCreateOptions
        {
            Name = "impact",
            Title = "Impact of a change",
            Description =
                "Report what a change to one declaration reaches: the projects that use it, nearest reference "
                + "first, each with the chain of project references that leads to it, the number of uses, the "
                + "files that use it and whether it is a test project. Only the projects this session loaded are "
                + "searched, and a use found by reflection is not one of them; the reason says so." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool DiagnosticsTool() => McpServerTool.Create(
        Diagnostics,
        new McpServerToolCreateOptions
        {
            Name = "diagnostics",
            Title = "Diagnostics",
            Description =
                "For stale inputs tier=refused means no current diagnostics: call session_load on trusted projects. Report the errors, warnings and infos the compiler finds in the projects this session loaded, "
                + "each with its rule id, its file, its span and the text of its line, errors first. Pass a "
                + "project name or assembly name to narrow the answer. The countsById summary covers all matches. Set includeGenerated=false to skip obj and generated files. Filter by severity (error, warning, info), "
                + "id (an exact rule such as CS0103) and file (a path or the end of one) to narrow it further. "
                + "Only the compiler runs: analyzers and "
                + "source generators of the project do not, so a rule or a generated member they would add is "
                + "not part of this answer, and the reason says so." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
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
            // A question a session cannot answer is an answer with the reason in it: the client learns
            // what to do next, and the session keeps serving the rest of the repository. A name of a
            // session that does not exist is answered the same way, with the list of the ones it serves.
            var failure = JsonSerializer.SerializeToElement(new
            {
                tier = SessionTiers.Map,
                code = "request_failed",
                nextAction = "review_reason",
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
