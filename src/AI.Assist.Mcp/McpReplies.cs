using System;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace AI.Assist.Mcp;

public interface IMcpReplies
{
    CallToolResult Answer<T>(Func<T> query);
    CallToolResult InvalidArguments(string reason);
}

/// <summary>Keep domain refusals distinct from execution errors, with one JSON representation for both MCP channels.</summary>
public sealed class McpReplies : IMcpReplies
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public CallToolResult InvalidArguments(string reason) =>
        Reply(new JsonObject { ["reason"] = reason, ["error"] = reason }, "error", "invalid_arguments", "check_arguments");

    public CallToolResult Answer<T>(Func<T> query)
    {
        try
        {
            var value = query();
            var body = JsonSerializer.SerializeToNode(value, _json)!.AsObject();
            var code = body["code"]?.GetValue<string>() ?? string.Empty;
            var action = body["nextAction"]?.GetValue<string>() ?? string.Empty;
            var stale = body["stale"]?.GetValue<bool>() == true;
            var status = "ok";
            if (value is SessionLoadResult load && (load.Projects.Count == 0 || load.Projects.Any(p => !p.Loaded)))
            {
                var partial = load.Projects.Any(p => p.Loaded);
                status = partial ? "partial" : "refused";
                code = partial ? "load_incomplete" : "load_failed";
                action = "check_project";
                if (string.IsNullOrEmpty(body["reason"]?.GetValue<string>()))
                    body["reason"] = "Some projects did not load. Check the errors in projects.";
            }
            else if (value is ChangeApplied { Applied: true } && (stale || code.Length > 0))
            {
                status = "partial";
                if (code.Length == 0) code = "refresh_required";
                if (action.Length == 0) action = "session_load";
            }
            else if (body["tier"]?.GetValue<string>() == SessionTiers.Refused ||
                value is ChangeApplied { Applied: false, Valid: false } ||
                value is ChangePreview { NoChanges: false, PlanId.Length: 0 } ||
                value is DataFlowResult { Code.Length: > 0 } or DiagnosticsResult { Code.Length: > 0 })
            {
                status = "refused";
                if (code.Length == 0) code = "request_refused";
                if (action.Length == 0) action = "review_reason";
            }
            else if (value is ResolveResult { Symbol: null, Candidates.Length: > 0, Stale: false })
            {
                status = "partial";
                code = "ambiguous_symbol";
                action = "inspect_candidates";
            }
            else if (stale)
            {
                status = "partial";
                if (code.Length == 0) code = "refresh_required";
                if (action.Length == 0) action = "session_load";
            }
            else if (value is SymbolCardResult { Symbol: null } or ResolveResult { Symbol: null, HasConstant: false }
                     or OutlineResult { Project.Length: 0, Entries.Length: 0, Reason.Length: > 0 }
                     or TypeResult { Type.Length: 0, Reason.Length: > 0 }
                     or DataFlowResult { Reason.Length: > 0 })
            {
                status = "not_found";
                code = "no_match";
                action = value is IAnswered { Generation: 0 } ? "session_load" : "check_arguments";
            }

            return Reply(body, status, code, action);
        }
        catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
        {
            var (code, action) = error switch
            {
                SessionSelectionException => ("invalid_session", "sessions_list"),
                ArgumentException or JsonException => ("invalid_arguments", "check_arguments"),
                UnauthorizedAccessException => ("access_denied", "check_permissions"),
                IOException => ("io_error", "check_files"),
                _ => ("request_failed", "review_reason")
            };
            return Reply(new JsonObject { ["reason"] = error.Message, ["error"] = error.Message },
                "error", code, action);
        }
    }

    private CallToolResult Reply(JsonObject body, string status, string code, string action)
    {
        body["status"] = status;
        body["code"] = code;
        body["nextAction"] = action;
        body["reason"] ??= string.Empty;
        body["tier"] ??= status == "error" ? SessionTiers.Refused : "session";
        body["generation"] ??= 0;
        body["stale"] ??= false;
        var data = JsonSerializer.SerializeToElement(body, _json);
        return new CallToolResult
        {
            StructuredContent = data,
            Content = [new TextContentBlock { Text = data.GetRawText() }],
            IsError = status == "error"
        };
    }
}
