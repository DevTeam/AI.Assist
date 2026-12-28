using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>The tools that preview and apply a change to the code a session holds.</summary>
/// <remarks>
/// A preview is always available and writes nothing. The one tool that writes checks the right of the
/// directory it changes and answers with the reason instead of failing: a client learns what the person
/// would have to declare when the server is started, rather than seeing a broken tool. The right belongs
/// to the directory, so one server may change a file of one of its sessions and refuse a file of another.
/// </remarks>
public sealed class ChangeTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IWorkspaceSessions _sessions;

    public ChangeTools(IWorkspaceSessions sessions)
    {
        _sessions = sessions;
    }

    public McpServerTool[] Create() => [RenameTool(), FormatTool(), AddUsingTool(), ApplyTool(),
        ExtractTool(), MoveTool(), SignatureTool(), OrganizeTool(), ValidateTool()];

    /// <summary>A preview of a rename, which writes nothing.</summary>
    public CallToolResult Rename(
        string id,
        string newName,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Changes.Rename(id, newName, cancellationToken));

    /// <summary>A preview of a format, which writes nothing.</summary>
    public CallToolResult Format(string file, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Changes.Format(file, cancellationToken));

    /// <summary>A preview of a using directive, which writes nothing.</summary>
    public CallToolResult AddUsing(
        string file,
        string @namespace,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Changes.AddUsing(file, @namespace, cancellationToken));

    /// <summary>Applies a previewed plan of the session when the directory allows writing.</summary>
    public CallToolResult Apply(string planId, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() =>
        {
            var lease = _sessions.ForQuery(session);
            if (!lease.MayWrite)
            {
                return lease.Changes.Refused(
                    planId,
                    "This session may not write: the directory " + lease.Root + " was declared read-only when "
                    + "the server started. The plan is held and nothing was changed. Declare the directory with "
                    + "--writable-root on the command line, or start the server with --allow-writes for a single "
                    + "--root, to apply it.");
            }

            return lease.Changes.Apply(planId);
        });

    private CallToolResult Organize(string file, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Changes.Refactor("organize_usings", file, string.Empty, string.Empty, 0, 0, cancellationToken));

    private McpServerTool OrganizeTool() => McpServerTool.Create(Organize, new McpServerToolCreateOptions
    {
        Name = "organize_usings_preview", Title = "Preview organize usings",
        Description = "Remove compiler-reported unnecessary imports and sort simple file-level using directives. Load the project first. Inspect the returned edits before calling apply_change with the planId.",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true
    });

    private CallToolResult Signature(string file, string id, string parameter, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Changes.Refactor("change_signature", file, parameter, id, 0, 0, cancellationToken));

    private McpServerTool SignatureTool() => McpServerTool.Create(Signature, new McpServerToolCreateOptions
    {
        Name = "change_signature_preview", Title = "Preview change signature",
        Description = "Add one optional parameter to an ordinary method by documentation id. Existing calls use the default value. Load the project first. Inspect the returned edits before calling apply_change with the planId.",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true
    });

    private CallToolResult Move(string file, string destination, string name, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Changes.Refactor("move_type", file, destination, name, 0, 0, cancellationToken));

    private McpServerTool MoveTool() => McpServerTool.Create(Move, new McpServerToolCreateOptions
    {
        Name = "move_type_preview", Title = "Preview move type",
        Description = "Move a named top-level type between existing files of one project with the same namespace. Load the project first. Inspect the returned edits before calling apply_change with the planId.",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true
    });

    private CallToolResult Validate(string planId, string? session = null) =>
        Answer(() => _sessions.ForQuery(session).Changes.Validate(planId));

    private McpServerTool ValidateTool() => McpServerTool.Create(Validate, new McpServerToolCreateOptions
    {
        Name = "validate_change", Title = "Validate a change plan",
        Description = "Check whether the preview planId still matches the session and all file ranges. Writes nothing. Check valid before applying.",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true
    });

    private CallToolResult Extract(string file, int startLine, int endLine, string name, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Changes.Refactor("extract_method", file, name, string.Empty, startLine, endLine, cancellationToken));

    private McpServerTool ExtractTool() => McpServerTool.Create(Extract, new McpServerToolCreateOptions
    {
        Name = "extract_method_preview", Title = "Preview extract method",
        Description = "Extract complete statements in a method block to a named local function. Lines are 1-based. Control transfers and escaping locals are unsupported. Load the project first. Inspect the returned edits before calling apply_change with the planId.",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true
    });

    private McpServerTool RenameTool() => McpServerTool.Create(
        Rename,
        new McpServerToolCreateOptions
        {
            Name = "rename_preview",
            Title = "Preview a rename",
            Description =
                "Edits are minimal text changes: length 0 inserts at start, and an empty after deletes. Preview a rename of one declaration by its documentation id: every written form of its name, "
                + "from the syntax the session compiled and not from a search for the text, with the file, the "
                + "span and the text each edit replaces. Writes no file and returns a planId. The name has to be "
                + "one C# identifier. A name written outside this session, in a comment or in a string, is not "
                + "part of the plan. The parameter session names the directory to ask about: pass the id "
                + "sessions_list reports, or omit it when the server serves one directory.",
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool FormatTool() => McpServerTool.Create(
        Format,
        new McpServerToolCreateOptions
        {
            Name = "format_preview",
            Title = "Preview a format",
            Description =
                "Preview a normalization of the whitespace of one file: no byte order mark, the line breaks the file "
                + "already uses, no whitespace at the end of a line, and a final line break. The tool has no opinion "
                + "about the shape of code and touches no other byte. Writes no file and returns a planId. The "
                + "parameter session names the directory to ask about: pass the id sessions_list reports, or omit "
                + "it when the server serves one directory.",
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool AddUsingTool() => McpServerTool.Create(
        AddUsing,
        new McpServerToolCreateOptions
        {
            Name = "add_using_preview",
            Title = "Preview a using directive",
            Description =
                "Preview the insertion of one using directive into a file: the file, the offset and the exact "
                + "text it inserts, as a planId. A namespace the file already imports is reported as no change. "
                + "The edit inserts one line after the directives the file has, or before its first member, and "
                + "touches nothing else. It is applied by apply_change like any other plan, and a missing import "
                + "is the most common reason a file does not compile: ask usings which namespace makes the name "
                + "bind first, so the plan adds a proven one. The parameter session names the directory to ask "
                + "about: pass the id sessions_list reports, or omit it when the server serves one directory.",
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool ApplyTool() => McpServerTool.Create(
        Apply,
        new McpServerToolCreateOptions
        {
            Name = "apply_change",
            Title = "Apply a previewed change",
            Description =
                "Apply a single-use plan from any *_preview tool or undoPlanId. Check code and nextAction on failure. This is "
                + "the only tool of the session that changes a file, and it works only for a directory the server "
                + "was started with as a writable root; for a read-only directory it answers with that reason and "
                + "writes nothing. Before it writes, it checks that every file of the plan is unchanged since the "
                + "preview and that every range still holds the text the plan predicted; when either fails it writes "
                + "nothing at all. A plan is used once. After writing it compiles the projects that hold the file "
                + "again, and their dependants, so the next answer describes the code as it is; when no loaded "
                + "project holds the file, the answer says to call session_load. The parameter session names the "
                + "directory to change: pass the id sessions_list reports, or omit it when the server serves one "
                + "directory.",
            ReadOnly = false,
            Destructive = true,
            Idempotent = false,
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
            // A refusal of a change names its reason in one field. The tool of a change answers with a
            // plan rather than with a question, so it has no level and no generation to report here.
            var failure = JsonSerializer.SerializeToElement(new { error = exception.Message, code = "request_failed", nextAction = "review_reason" }, Json);
            return new CallToolResult
            {
                StructuredContent = failure,
                Content = [new TextContentBlock { Text = failure.GetRawText() }],
                IsError = true
            };
        }
    }
}
