using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
