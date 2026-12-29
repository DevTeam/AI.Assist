using System.Text.Json;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The spike of the MCP server: a session is started as a real process, driven over its standard
/// streams, and checked for the two properties a library test cannot see. The standard output of the
/// command carries protocol messages and nothing else, and the session answers from the map without
/// starting a compiler or a project evaluation.
/// </summary>
public class McpSessionTests
{
    private const int InitializeId = 1;
    private const int ListToolsId = 2;
    private const int StatusId = 3;

    private readonly RepositoryLocations _locations = new();

    [Fact]
    public void ComponentManifestShipsEveryPlaybookAndCoversTheLiveTools()
    {
        var root = AppContext.BaseDirectory;
        var manifest = JsonElement.Parse(File.ReadAllText(Path.Combine(root, "component.json")));
        manifest.GetProperty("schemaVersion").GetInt32().ShouldBe(1);
        manifest.GetProperty("version").GetString().ShouldNotBeNullOrWhiteSpace();
        manifest.GetProperty("version").GetString()!.ShouldNotContain("@");
        manifest.GetProperty("icon").GetString()!.ShouldStartWith("M");
        var server = manifest.GetProperty("server");
        var bundle = JsonElement.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        bundle.GetProperty("version").GetString().ShouldBe(manifest.GetProperty("version").GetString());
        bundle.GetProperty("name").GetString().ShouldBe("ai-assist");
        File.Exists(Path.Combine(root, bundle.GetProperty("icon").GetString()!)).ShouldBeTrue();
        bundle.GetProperty("user_config").GetProperty("project_root").GetProperty("required").GetBoolean().ShouldBeTrue();
        var binary = bundle.GetProperty("server");
        binary.GetProperty("entry_point").GetString().ShouldBe(server.GetProperty("entryPoint").GetString());
        var config = binary.GetProperty("mcp_config");
        config.GetProperty("command").GetString().ShouldBe("dotnet");
        config.GetProperty("args").EnumerateArray().Select(arg => arg.GetString()).ToArray()
            .ShouldBe(new[] { "${__dirname}/AI.Assist.Cli.dll", "mcp", "--root", "${user_config.project_root}" });
        File.Exists(Path.Combine(root, server.GetProperty("entryPoint").GetString()!)).ShouldBeTrue();
        server.GetProperty("arguments")[0].GetString().ShouldBe("mcp");
        var skills = manifest.GetProperty("skills").EnumerateArray().Select(item => item.GetString()!).ToArray();
        skills.Order().ShouldBe(new[] { "code-change", "code-diagnose", "code-impact", "code-map" });
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in skills)
        {
            var lines = File.ReadAllLines(Path.Combine(root, "skills", id, "SKILL.md"));
            lines.ShouldContain("name: " + id);
            lines.ShouldContain(line => line.StartsWith("  icon: 'M", StringComparison.Ordinal));
            var tools = lines.Single(line => line.StartsWith("allowed-tools: ", StringComparison.Ordinal))
                ["allowed-tools: ".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            tools.Contains("apply_change").ShouldBe(id == "code-change");
            covered.UnionWith(tools);
        }
        covered.ExceptWith(["tool_search", "read_text_file", "grep_files", "search_files", "ask_user"]);
        using var session = Start();
        session.Request(1, "initialize", new
        {
            protocolVersion = "2025-06-18", capabilities = new { },
            clientInfo = new { name = "component", version = "1" }
        });
        session.Notify("notifications/initialized");
        var listed = session.Request(2, "tools/list", new { }).GetProperty("result").GetProperty("tools");
        covered.Order().ShouldBe(listed.EnumerateArray().Select(item => item.GetProperty("name").GetString()!).Order());
    }

    [Fact]
    public void EveryToolReturnsTheSameJsonContractEvenWhenBindingFails()
    {
        using var repo = new TempRepo();
        using var session = McpSession.Start(repo.Root);
        session.Request(1, "initialize", new
        {
            protocolVersion = "2025-06-18", capabilities = new { },
            clientInfo = new { name = "contract", version = "1" }
        });
        session.Notify("notifications/initialized");
        var tools = session.Request(2, "tools/list", new { }).GetProperty("result").GetProperty("tools");
        var id = 2;
        foreach (var tool in tools.EnumerateArray())
        {
            var name = tool.GetProperty("name").GetString();
            var result = session.Request(++id, "tools/call", new { name, arguments = new { } }).GetProperty("result");
            result.TryGetProperty("structuredContent", out var body).ShouldBeTrue($"{name}: {result}");
            var text = result.GetProperty("content")[0].GetProperty("text").GetString();
            JsonElement.DeepEquals(body, JsonElement.Parse(text!)).ShouldBeTrue(name);
            foreach (var key in new[] { "status", "code", "reason", "nextAction", "tier" })
                body.GetProperty(key).ValueKind.ShouldBe(JsonValueKind.String, name);
            body.GetProperty("generation").GetInt32().ShouldBeGreaterThanOrEqualTo(0);
            body.GetProperty("stale").GetBoolean().ShouldBeFalse();
            var status = body.GetProperty("status").GetString();
            (result.TryGetProperty("isError", out var error) && error.GetBoolean()).ShouldBe(status == "error");
            if (name == "get_symbol") body.GetProperty("code").GetString().ShouldBe("invalid_arguments");
            if (name == "sessions_list") status.ShouldBe("ok");
        }
    }

    [Fact]
    public void ShouldAnswerTheHandshakeOfAClient()
    {
        using var session = Start();
        var answer = session.Request(InitializeId, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
        });

        var result = answer.GetProperty("result");
        result.TryGetProperty("serverInfo", out var server).ShouldBeTrue();
        server.GetProperty("name").GetString().ShouldBe(McpHost.ServerName);
        result.GetProperty("capabilities").TryGetProperty("tools", out _).ShouldBeTrue();
    }

    [Fact]
    public void ShouldPublishTheStatusTool()
    {
        using var session = Start();
        session.Request(InitializeId, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
        });
        session.Notify("notifications/initialized");

        var answer = session.Request(ListToolsId, "tools/list", new { });
        var names = Names(answer);

        names.ShouldContain("session_status");

        // The declarations of a tool are annotated as the protocol requires, because a client decides
        // what to confirm with a person from them, not from the description.
        var tool = Tools(answer).Single(tool => tool.GetProperty("name").GetString() == "session_status");
        tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean().ShouldBeTrue();
        tool.GetProperty("inputSchema").GetProperty("type").GetString().ShouldBe("object");
    }

    [Fact]
    public void ShouldPublishEverySemanticToolItDocuments()
    {
        using var session = Start();
        session.Request(InitializeId, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
        });
        session.Notify("notifications/initialized");

        var answer = session.Request(ListToolsId, "tools/list", new { });
        var names = Names(answer);

        // A tool that exists in the code but not in this list is a tool no client can call, and nothing
        // else would tell: these are the ones that answer from a compilation and are documented in the
        // README and in the code map skill.
        foreach (var name in new[]
                 {
                     "resolve_at", "check_code", "infer_type", "members", "data_flow", "usings", "call_graph",
                     "overrides", "add_using_preview"
                 })
        {
            names.ShouldContain(name);
        }

        // The semantic tools answer from a compilation and write nothing, so each one declares itself
        // read-only: a client decides what to confirm with a person from these annotations and not from
        // the description.
        foreach (var tool in Tools(answer))
        {
            var name = tool.GetProperty("name").GetString()!;
            if (name is not ("resolve_at" or "check_code" or "infer_type" or "members" or "data_flow" or "usings"
                or "call_graph" or "overrides" or "add_using_preview"))
            {
                continue;
            }

            tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean().ShouldBeTrue(name);
        }

        // A CancellationToken of a delegate is the cancellation of the request and not an argument of the
        // tool: a client that saw it in the schema would be asked to send a value it cannot build, and the
        // request could never be cancelled.
        foreach (var tool in Tools(answer))
        {
            var schema = tool.GetProperty("inputSchema").GetRawText();
            schema.ShouldNotContain("cancellationToken");
        }
    }

    [Fact]
    public void ShouldReportTheMapOfTheRepositoryItServes()
    {
        using var session = Start();
        session.Request(InitializeId, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
        });
        session.Notify("notifications/initialized");

        var answer = session.Request(StatusId, "tools/call", new { name = "session_status", arguments = new { } });
        using var status = JsonDocument.Parse(StatusText(answer));
        var root = status.RootElement;

        root.GetProperty("tier").GetString().ShouldBe(SessionTiers.Map);
        root.GetProperty("root").GetString().ShouldNotBeNullOrEmpty();
        root.TryGetProperty("projects", out var projects).ShouldBeTrue();
        projects.ValueKind.ShouldBe(JsonValueKind.Array);
    }

    [Fact]
    public void ShouldPublishExactlyTheDocumentedTools()
    {
        using var session = Start();
        session.Request(InitializeId, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
        });
        session.Notify("notifications/initialized");

        var answer = session.Request(ListToolsId, "tools/list", new { });
        var names = Names(answer);

        // The README table of the MCP server is a contract: a missing tool is one no client can call,
        // and an extra one is a capability the documentation does not describe. Both are failures.
        string[] documented =
        [
            "validate_change", "find_unused_symbols", "extract_method_preview", "move_type_preview", "change_signature_preview", "organize_usings_preview",
            "add_using_preview", "apply_change", "call_graph", "check_code", "data_flow", "diagnostics",
            "find_references", "find_symbol", "format_preview", "get_symbol", "impact", "infer_type", "members",
            "outline", "overrides", "rename_preview", "resolve_at", "session_load", "session_status",
            "sessions_list", "symbol_at", "type_hierarchy", "usings"
        ];

        names.OrderBy(name => name, StringComparer.Ordinal).ShouldBe(documented.OrderBy(name => name, StringComparer.Ordinal));

        // Every published tool has an annotation set and a schema of an object, which is what a client
        // validates a call against before sending it. A client decides what to confirm with a person from
        // the annotations: a tool that only reads declares itself read-only, and only apply_change is
        // allowed to be destructive. session_load is not read-only in its cost, so it may leave the hint
        // unset rather than claim a property it does not have.
        foreach (var tool in Tools(answer))
        {
            var name = tool.GetProperty("name").GetString()!;
            var annotations = tool.GetProperty("annotations");
            annotations.TryGetProperty("idempotentHint", out _).ShouldBeTrue(name);
            tool.GetProperty("inputSchema").GetProperty("type").GetString().ShouldBe("object", name);
            tool.GetProperty("inputSchema").GetRawText().ShouldNotContain("cancellationToken", Case.Insensitive, name);

            if (name is "apply_change")
            {
                annotations.GetProperty("destructiveHint").GetBoolean().ShouldBeTrue(name);
                annotations.GetProperty("readOnlyHint").GetBoolean().ShouldBeFalse(name);
                continue;
            }

            annotations.GetProperty("destructiveHint").GetBoolean().ShouldBeFalse(name);
            if (name is not "session_load")
            {
                annotations.GetProperty("readOnlyHint").GetBoolean().ShouldBeTrue(name);
            }
        }
    }

    [Fact]
    public void ShouldWriteNothingToStandardOutputButProtocolMessages()
    {
        using var session = Start();
        session.Request(InitializeId, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
        });
        session.Notify("notifications/initialized");
        session.Request(ListToolsId, "tools/list", new { });
        session.Request(StatusId, "tools/call", new { name = "session_status", arguments = new { } });
        session.Stop().ShouldBe(0);

        var lines = session.StandardOutput;
        lines.ShouldNotBeEmpty();

        // The reason this test exists: a single line of prose on the standard output is a broken
        // session for every client, and nothing inside the process can observe it.
        foreach (var line in lines)
        {
            using var _ = JsonDocument.Parse(line);
        }

        // Every word the server says about itself goes to the error stream, where a log belongs.
        session.StandardError.ShouldContain("listening on stdio");
    }

    [Fact]
    public void ShouldAnswerTheStatusFromTheMapWithoutACompiler()
    {
        // A directory whose build wrote no map is the cheapest way to prove that the status reads and
        // does not compile: a session that started a project evaluation would either fail or take
        // seconds, and a directory that is not a project at all must still produce an answer.
        var empty = Path.Combine(Path.GetTempPath(), "ai-assist-mcp-status-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            using var session = McpSession.Start(empty);
            session.Request(InitializeId, "initialize", new
            {
                protocolVersion = "2025-06-18",
                capabilities = new { },
                clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
            });
            session.Notify("notifications/initialized");

            var answer = session.Request(StatusId, "tools/call", new { name = "session_status", arguments = new { } });
            using var status = JsonDocument.Parse(StatusText(answer));
            var root = status.RootElement;

            root.GetProperty("tier").GetString().ShouldBe(SessionTiers.Map);
            root.GetProperty("projects").GetArrayLength().ShouldBe(0);

            // A session that cannot answer at a higher level says why, so a caller can act instead of
            // believing an empty answer means the code has no declarations.
            root.GetProperty("reason").GetString().ShouldNotBeNullOrEmpty();
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    public void ShouldRefuseAnUnknownCardOnAServerWithoutTheMapFallback()
    {
        var empty = Path.Combine(Path.GetTempPath(), "ai-assist-mcp-strict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(empty);
        try
        {
            using var session = McpSession.Start(empty, "--no-map-fallback");
            session.Request(InitializeId, "initialize", new
            {
                protocolVersion = "2025-06-18",
                capabilities = new { },
                clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
            });
            session.Notify("notifications/initialized");

            var answer = session.Request(
                ListToolsId + 1,
                "tools/call",
                new { name = "get_symbol", arguments = new { id = "T:Missing.Type" } });
            using var card = JsonDocument.Parse(StatusText(answer));
            var root = card.RootElement;

            // The card of a declaration the session does not hold is a refusal on this server, and the
            // refusal reaches the client through the tool rather than being replaced by a plain error.
            root.GetProperty("tier").GetString().ShouldBe(SessionTiers.Refused);
            root.GetProperty("reason").GetString()!.ShouldContain("--no-map-fallback");
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    public void ShouldServeSeveralDirectoriesFromOneProcess()
    {
        // Two directories with no map are the cheapest pair to serve: what the test proves is the
        // routing of a call to a session, not the content of an answer.
        var alpha = NewDirectory();
        var beta = NewDirectory();
        try
        {
            using var session = McpSession.Start(alpha, "--root", beta);
            session.Request(InitializeId, "initialize", new
            {
                protocolVersion = "2025-06-18",
                capabilities = new { },
                clientInfo = new { name = "ai-assist-test", version = "1.0.0" }
            });
            session.Notify("notifications/initialized");

            var listed = Text(session.Request(ListToolsId + 1, "tools/call", new { name = "sessions_list", arguments = new { } }));
            using var sessions = JsonDocument.Parse(listed);
            var names = sessions.RootElement.GetProperty("sessions").EnumerateArray()
                .Select(entry => entry.GetProperty("id").GetString()!).ToArray();

            // One process serves both directories, and the ids are the names a client passes back.
            names.Length.ShouldBe(2);
            names.ShouldContain(Path.GetFileName(alpha));
            names.ShouldContain(Path.GetFileName(beta));
            sessions.RootElement.GetProperty("maxSessions").GetInt32().ShouldBe(SessionPlan.DefaultMaxSessions);

            // A call that names none cannot be answered without a guess, so it names what it serves.
            var refused = Text(session.Request(ListToolsId + 2, "tools/call", new { name = "session_status", arguments = new { } }));
            refused.ShouldContain(Path.GetFileName(alpha));
            refused.ShouldContain(Path.GetFileName(beta));

            // A session named by a call is the one that answers, and its answer names its own root.
            var named = Text(session.Request(ListToolsId + 3, "tools/call", new
            {
                name = "session_status",
                arguments = new { session = Path.GetFileName(beta) }
            }));
            using var status = JsonDocument.Parse(named);
            status.RootElement.GetProperty("root").GetString()!.Replace('\\', '/').ShouldEndWith(Path.GetFileName(beta));

            // A directory the server was not started with is refused instead of opened.
            var unknown = Text(session.Request(ListToolsId + 4, "tools/call", new
            {
                name = "session_status",
                arguments = new { session = "nowhere" }
            }));
            unknown.ShouldContain("nowhere");
            unknown.ShouldContain(Path.GetFileName(alpha));
        }
        finally
        {
            Directory.Delete(alpha, recursive: true);
            Directory.Delete(beta, recursive: true);
        }
    }

    /// <summary>The answer of a tool as the text a model reads.</summary>
    private static string Text(JsonElement answer) => StatusText(answer);

    private static string NewDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "ai-assist-mcp-sessions-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>The answer of the tool as the text a model reads, which is the structured content.</summary>
    private static string StatusText(JsonElement answer)
    {
        var content = answer.GetProperty("result").GetProperty("content");
        return content[0].GetProperty("text").GetString()!;
    }

    private static IEnumerable<JsonElement> Tools(JsonElement answer) =>
        answer.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();

    private static List<string> Names(JsonElement answer) =>
        Tools(answer).Select(tool => tool.GetProperty("name").GetString()!).ToList();

    private McpSession Start()
    {
        // The repository is the case a session is normally started in: it has a snapshot, and its
        // work directories hold the maps of the samples.
        return McpSession.Start(_locations.Root);
    }
}
