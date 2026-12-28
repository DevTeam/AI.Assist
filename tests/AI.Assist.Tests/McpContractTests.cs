using System.Text.Json;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The contract of the MCP tools as a client sees it: what each answer carries, and what a server
/// started without a fallback to the map refuses through the tool layer rather than only through the
/// query objects a unit test drives directly.
/// </summary>
public class McpContractTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text() => \"hi\";\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _directories = new();

    [Fact]
    public void PartialWriteResultKeepsAppliedAndNeverSuggestsRetryingTheWrite()
    {
        var replies = new McpReplies();
        var reply = replies.Answer(() => new ChangeApplied { Applied = true, Valid = true, Stale = true });
        var body = reply.StructuredContent!.Value;
        body.GetProperty("applied").GetBoolean().ShouldBeTrue();
        body.GetProperty("status").GetString().ShouldBe("partial");
        body.GetProperty("code").GetString().ShouldBe("refresh_required");
        body.GetProperty("nextAction").GetString().ShouldBe("session_load");
        reply.IsError.ShouldBe(false);
    }

    [Fact]
    public void CancellationIsNotAnErrorReply()
    {
        Should.Throw<OperationCanceledException>(() =>
            new McpReplies().Answer<int>(() => throw new OperationCanceledException()));
    }

    [Fact]
    public void ShouldKeepTheRefusalOfAnUnknownCardThroughTheGetSymbolTool()
    {
        var root = NewDirectory();
        var sessions = Store(mapFallback: false, new SessionRoot("empty", root, mayWrite: false));

        var answer = new SymbolTools(new McpReplies(), sessions).Get("T:Missing.Type");
        var structured = answer.StructuredContent!.Value;

        // The tool once threw the card away and answered with a plain failure at the map tier; the card
        // of the strict server is the refusal with the flag named, and the tool has to pass it on.
        answer.IsError.ShouldBe(false);
        structured.GetProperty("tier").GetString().ShouldBe(SessionTiers.Refused);
        structured.GetProperty("reason").GetString()!.ShouldContain("--no-map-fallback");
        structured.TryGetProperty("symbol", out var symbol).ShouldBeTrue();
        symbol.ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void ShouldAnswerAnUnknownCardFromTheMapWhenTheFallbackIsAllowed()
    {
        var root = NewDirectory();
        var sessions = Store(mapFallback: true, new SessionRoot("empty", root, mayWrite: false));

        var answer = new SymbolTools(new McpReplies(), sessions).Get("T:Missing.Type");
        var structured = answer.StructuredContent!.Value;

        // The normal mode still answers, and the reason tells the caller why no card was found without
        // calling the session broken.
        answer.IsError.ShouldBe(false);
        structured.GetProperty("tier").GetString().ShouldBe(SessionTiers.Map);
        structured.GetProperty("status").GetString().ShouldBe("not_found");
        structured.GetProperty("reason").GetString()!.ShouldContain("Missing.Type");
    }

    [Fact]
    public void ShouldCarryTheGenerationAndStalenessInTheStatusOfTheTool()
    {
        var root = NewProject("Fresh");
        var sessions = Store(mapFallback: true, new SessionRoot("fresh", root, mayWrite: false));
        var lease = sessions.Get(null);
        var loaded = lease.Session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        var status = new SessionStatusTool(new McpReplies(), sessions, new SessionStatusReader(new TestServices())).Status();
        var structured = status.StructuredContent!.Value;

        // Every answer carries the provenance, and the status is the first answer a client reads: it
        // names the generation and whether the loaded code moved on since it was compiled.
        structured.GetProperty("generation").GetInt32().ShouldBe(lease.Session.Generation);
        structured.GetProperty("generation").GetInt32().ShouldBeGreaterThan(0);
        structured.GetProperty("stale").GetBoolean().ShouldBeFalse();

        File.AppendAllText(Path.Combine(root, "Hello.cs"), "\n// edited after the load\n");

        var changed = new SessionStatusTool(new McpReplies(), sessions, new SessionStatusReader(new TestServices())).Status();
        changed.StructuredContent!.Value.GetProperty("stale").GetBoolean().ShouldBeFalse();
        changed.StructuredContent.Value.GetProperty("generation").GetInt32().ShouldBe(loaded.Generation + 1);
        File.AppendAllText(Path.Combine(root, "Fresh.csproj"), "\n");
        var structural = new SessionStatusTool(new McpReplies(), sessions, new SessionStatusReader(new TestServices())).Status();
        structural.StructuredContent!.Value.GetProperty("code").GetString().ShouldBe("build_input_changed");
        structural.StructuredContent.Value.GetProperty("nextAction").GetString().ShouldBe("session_load");
    }

    [Fact]
    public void ShouldStampALoadWithItsGenerationAndCallAFailedStrictLoadRefused()
    {
        var root = NewProject("Fresh");
        var services = new TestServices();
        var relaxed = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        var loaded = relaxed.Load("Fresh", CancellationToken.None);

        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);
        loaded.Generation.ShouldBe(relaxed.Generation);
        loaded.Generation.ShouldBeGreaterThan(0);
        loaded.Stale.ShouldBeFalse();

        var strict = new WorkspaceSession(root, services, new FailingQuery(), mapFallback: false);
        var failed = strict.Load("Fresh", CancellationToken.None);

        failed.Tier.ShouldBe(SessionTiers.Refused);
        failed.Reason.ShouldContain("no build");
        failed.Reason.ShouldContain("--no-map-fallback");
    }

    private WorkspaceSessions Store(bool mapFallback, params SessionRoot[] roots) =>
        new(
            new SessionPlan(roots, SessionPlan.DefaultMaxSessions, mapFallback),
            new TestServices(),
            new ProjectQuery(new MsBuild()),
            new ResponseBudget(ResponseBudget.Default),
            new RecordingStdErr());

    private string NewDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _directories.Add(root);
        return root;
    }

    private string NewProject(string name)
    {
        var root = NewDirectory();
        File.WriteAllText(
            Path.Combine(root, name + ".csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(root, "Hello.cs"), Source);
        return root;
    }

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // A compiled file may still be held on Windows; a leftover directory is harmless.
            }
        }

        _directories.Clear();
    }

    /// <summary>The answer of a build that could not compile, so a session falls back to the map.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }
}
