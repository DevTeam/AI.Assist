using System.Text.Json;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The tier and the reason of <c>session_status</c>: the status is the first answer a client reads, so
/// it names the level the session can answer at right now and why it is not at a higher one.
/// </summary>
public class McpSessionStatusTierTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text() => \"hi\";\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _roots = new();

    [Fact]
    public void ShouldNameSessionLoadBeforeAProjectIsLoaded()
    {
        var root = NewProject();
        var store = Store(root, mapFallback: true);

        var status = Status(store);

        // Nothing is compiled yet, so the answer is at the map tier and the reason says what would reach
        // the compilation tier.
        status.GetProperty("tier").GetString().ShouldBe(SessionTiers.Map);
        status.GetProperty("reason").GetString()!.ShouldContain("session_load");
    }

    [Fact]
    public void ShouldReportTheCompilationTierOnceAProjectIsLoaded()
    {
        var root = NewProject();
        var store = Store(root, mapFallback: true);
        var lease = store.Get(null);
        var loaded = lease.Session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        var status = Status(store);

        // The session holds a compilation now, so the status names that level instead of the map tier
        // with an empty reason that claims the session is at the level it reports.
        status.GetProperty("tier").GetString().ShouldBe(SessionTiers.Compilation);
        status.GetProperty("reason").GetString().ShouldBeEmpty();
        status.GetProperty("generation").GetInt32().ShouldBe(lease.Session.Generation);
    }

    [Fact]
    public void ShouldRefuseTheStatusOfAStrictServerThatHoldsNoCompilation()
    {
        var root = NewProject();
        var store = Store(root, mapFallback: false);

        var status = Status(store);

        // A server started with --no-map-fallback refuses a map answer, and the status is an answer:
        // the tier says refused and the reason names the flag and the call that would reach a compilation.
        status.GetProperty("tier").GetString().ShouldBe(SessionTiers.Refused);
        status.GetProperty("reason").GetString()!.ShouldContain("--no-map-fallback");
        status.GetProperty("reason").GetString()!.ShouldContain("session_load");
    }

    [Fact]
    public void ShouldReportTheCompilationTierOfAStrictServerOnceAProjectIsLoaded()
    {
        var root = NewProject();
        var store = Store(root, mapFallback: false);
        var lease = store.Get(null);
        lease.Session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);

        var status = Status(store);

        status.GetProperty("tier").GetString().ShouldBe(SessionTiers.Compilation);
        status.GetProperty("reason").GetString().ShouldBeEmpty();
    }

    private static JsonElement Status(IWorkspaceSessions store)
    {
        var answer = new SessionStatusTool(new McpReplies(), store, new SessionStatusReader(new TestServices())).Status();
        (answer.IsError ?? false).ShouldBeFalse();
        return answer.StructuredContent!.Value;
    }

    private WorkspaceSessions Store(string root, bool mapFallback) =>
        new(
            new SessionPlan([new SessionRoot("fresh", root, mayWrite: false)], SessionPlan.DefaultMaxSessions, mapFallback),
            new TestServices(),
            new ProjectQuery(new MsBuild()),
            new ResponseBudget(ResponseBudget.Default),
            new RecordingStdErr());

    private string NewProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-status-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _roots.Add(root);
        File.WriteAllText(
            Path.Combine(root, "Fresh.csproj"),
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
        foreach (var root in _roots)
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A compiled file may still be held on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }
}
