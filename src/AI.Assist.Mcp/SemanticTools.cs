using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// The tools that answer what the compiler bound and what it would say about text that is not on disk.
/// </summary>
/// <remarks>
/// They are separate from the tools of the map on purpose. A question about a binding is not a question
/// about a declaration: the map of the last build cannot answer it, and neither can text, so these
/// tools read the compilation of the session and say so when the session holds none. They write
/// nothing, including the one that checks a caller's text: an edit is verified before it is written, not
/// after.
/// </remarks>
public sealed class SemanticTools
{
    /// <summary>
    /// What every description of this class says about <c>session</c>. One sentence, repeated per tool:
    /// a client reads the description of the tool it calls and not the description of its neighbour.
    /// </summary>
    private const string SessionHelp =
        " The parameter session names the directory to ask about: pass the id sessions_list reports, or omit "
        + "it when the server serves one directory.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IWorkspaceSessions _sessions;

    public SemanticTools(IWorkspaceSessions sessions)
    {
        _sessions = sessions;
    }

    public McpServerTool[] Create() => [ResolveTool(), CheckTool()];

    /// <summary>What the compiler bound at a position of a file.</summary>
    public CallToolResult Resolve(string file, int line, int column, string? session = null) =>
        Answer(() => _sessions.Get(session).Semantic.Resolve(file ?? string.Empty, line, column));

    /// <summary>The problems of a file, over caller-supplied text when it is given.</summary>
    public CallToolResult Check(string file, string? text = null, string? session = null) =>
        Answer(() => _sessions.Get(session).Semantic.Check(file ?? string.Empty, text));

    private McpServerTool ResolveTool() => McpServerTool.Create(
        Resolve,
        new McpServerToolCreateOptions
        {
            Name = "resolve_at",
            Title = "Resolve a position",
            Description =
                "Report what the compiler bound at a file, line and column, all 1-based: the symbol overload "
                + "resolution chose with its signature and span, the candidates it refused with the reason it "
                + "chose none, the full name an identifier is an alias of, and the constant an expression folds "
                + "to. It answers a different question from symbol_at, which names the declaration a position "
                + "sits in: this tool names what a name or a call means, which no text search and no map can "
                + "answer. It needs the compilation of the project, so call session_load first; without it the "
                + "answer says so." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool CheckTool() => McpServerTool.Create(
        Check,
        new McpServerToolCreateOptions
        {
            Name = "check_code",
            Title = "Check code before writing it",
            Description =
                "Report the errors and warnings of the compiler for one file, over the text a caller sends or, "
                + "when it sends none, over the file as it is on disk. A sent text is parsed and substituted "
                + "into the compilation the session holds, so an edit is checked before it is written and no "
                + "file changes. Each problem carries its rule id, severity, file, span and the text of its "
                + "line, and errors are counted separately. Only the compiler runs: an analyzer and a source "
                + "generator of the project add nothing here." + SessionHelp,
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
            // A question a session cannot answer is an answer with the reason in it: a caller learns what
            // to do next, and the session keeps serving the rest of the repository.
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
