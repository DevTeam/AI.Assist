using System;
using System.Text.Encodings.Web;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>The tools that preview and apply a change to the code a session holds.</summary>
/// <remarks>
/// A preview is always available and writes nothing. The one tool that writes checks the flag of the
/// run first and answers with the reason instead of failing: a client learns what to ask the person for
/// rather than seeing a broken tool.
/// </remarks>
public sealed class ChangeTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IChangeQuery _changes;
    private readonly IWriteAccess _writes;

    public ChangeTools(IChangeQuery changes, IWriteAccess writes)
    {
        _changes = changes;
        _writes = writes;
    }

    public McpServerTool[] Create() => [RenameTool(), FormatTool(), ApplyTool()];

    /// <summary>A preview of a rename, which writes nothing.</summary>
    public CallToolResult Rename(string id, string newName) =>
        Answer(() => _changes.Rename(id ?? string.Empty, newName ?? string.Empty));

    /// <summary>A preview of a format, which writes nothing.</summary>
    public CallToolResult Format(string file) => Answer(() => _changes.Format(file ?? string.Empty));

    /// <summary>Applies a previewed plan when this run allows writing.</summary>
    public CallToolResult Apply(string planId) =>
        Answer(() =>
        {
            if (!_writes.Allowed)
            {
                return new ChangeApplied
                {
                    PlanId = planId ?? string.Empty,
                    Reason = "This session may not write: it was started without --allow-writes. The plan is held "
                             + "and nothing was changed. Start the command with --allow-writes to apply it."
                };
            }

            return _changes.Apply(planId ?? string.Empty);
        });

    private McpServerTool RenameTool() => McpServerTool.Create(
        Rename,
        new McpServerToolCreateOptions
        {
            Name = "rename_preview",
            Title = "Preview a rename",
            Description =
                "Preview a rename of one declaration by its documentation id: every written form of its name, "
                + "from the syntax the session compiled and not from a search for the text, with the file, the "
                + "span and the text each edit replaces. Writes no file and returns a planId. The name has to be "
                + "one C# identifier. A name written outside this session, in a comment or in a string, is not "
                + "part of the plan.",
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
                + "about the shape of code and touches no other byte. Writes no file and returns a planId.",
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
                "Write the edits of a plan made by rename_preview or format_preview. This is the only tool of the "
                + "session that changes a file, and it works only when the server was started with --allow-writes; "
                + "without the flag it answers with that reason and writes nothing. Before it writes, it checks that "
                + "every file of the plan is unchanged since the preview and that every range still holds the text "
                + "the plan predicted; when either fails it writes nothing at all. A plan is used once. Call "
                + "session_load afterwards, because the compilations the session holds describe the text as it was.",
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
            var failure = JsonSerializer.SerializeToElement(new { error = exception.Message }, Json);
            return new CallToolResult
            {
                StructuredContent = failure,
                Content = [new TextContentBlock { Text = failure.GetRawText() }],
                IsError = true
            };
        }
    }
}
