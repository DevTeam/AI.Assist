using System;
using System.IO;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The strict mode of a server: a question the loaded compilations cannot answer is refused instead of
/// being answered from the map of the last build.
/// </summary>
/// <remarks>
/// A refusal has to be distinguishable from an empty result, or a caller reads "the code holds none" in
/// an answer that meant "this server does not describe older code". That is why the tier of a refusal is
/// a value of its own and the reason names the flag that produced it.
/// </remarks>
public class StrictModeTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text() => \"hi\";\n"
        + "    }\n"
        + "}\n";

    private readonly string _root;

    public StrictModeTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ai-assist-strict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(
            Path.Combine(_root, "Fresh.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(_root, "Hello.cs"), Source);
    }

    [Fact]
    public void ShouldRefuseASearchInsteadOfReadingTheMap()
    {
        var (_, symbols) = Query(mapFallback: false);

        var result = symbols.Find("Hello", 50);

        result.Tier.ShouldBe(SessionTiers.Refused);
        result.Reason.ShouldContain("--no-map-fallback");
        result.Reason.ShouldContain("session_load");
        result.Symbols.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReadTheMapWhenTheServerAllowsTheFallback()
    {
        var (_, symbols) = Query(mapFallback: true);

        var result = symbols.Find("Hello", 50);

        // The same question on a server of the default mode is answered, and the answer says which level
        // it came from. The two modes differ in the tier and not in the question.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldNotContain("--no-map-fallback");
    }

    [Fact]
    public void ShouldRefuseEveryQuestionThatNeedsACompilation()
    {
        var (session, symbols) = Query(mapFallback: false);

        // Every tool that reads a binding has to obey the mode: one of them answering from the map would
        // be enough for a caller to believe the code was compiled.
        symbols.At("Hello.cs", 5, 30).Tier.ShouldBe(SessionTiers.Refused);
        symbols.Diagnostics(null, 50).Tier.ShouldBe(SessionTiers.Refused);
        symbols.Hierarchy("T:Fresh.Hello", 50).Tier.ShouldBe(SessionTiers.Refused);
        symbols.Impact("T:Fresh.Hello", 50).Tier.ShouldBe(SessionTiers.Refused);
        symbols.References("T:Fresh.Hello", 50).Tier.ShouldBe(SessionTiers.Refused);

        // The semantic tools refuse through the same tier, and their reasons name the missing load.
        var semantic = new RoslynQuery(new TestServices(), session, symbols);
        semantic.Resolve("Hello.cs", 5, 30).Tier.ShouldBe(SessionTiers.Refused);
        semantic.Usings("Hello.cs").Tier.ShouldBe(SessionTiers.Refused);
    }

    [Fact]
    public void ShouldAnswerNormallyOnceAProjectIsLoaded()
    {
        var (session, symbols) = Query(mapFallback: false);
        var loaded = session.Load("Fresh", CancellationToken.None);
        loaded.Tier.ShouldBe(SessionTiers.Compilation, loaded.Reason);

        // The mode restricts the fallback and nothing else: a compiled project answers as it always did.
        var result = symbols.Find("Hello", 50);

        result.Tier.ShouldBe(SessionTiers.Compilation);
        result.Symbols.ShouldNotBeEmpty();
    }

    [Fact]
    public void ShouldReportTheModeInThePlanOfTheServer()
    {
        var strict = new SessionPlan([new SessionRoot("fresh", _root, false)], SessionPlan.DefaultMaxSessions, mapFallback: false);
        var relaxed = new SessionPlan([new SessionRoot("fresh", _root, false)], SessionPlan.DefaultMaxSessions);

        // A caller learns the mode from the tool that answers what it may ask about, not by discovering it
        // in a refusal.
        strict.MapFallback.ShouldBeFalse();
        relaxed.MapFallback.ShouldBeTrue();
    }

    [Fact]
    public void ShouldReportTheModeInTheListOfSessions()
    {
        var strict = new WorkspaceSessions(
            new SessionPlan([new SessionRoot("fresh", _root, false)], SessionPlan.DefaultMaxSessions, mapFallback: false),
            new TestServices(),
            new ProjectQuery(new MsBuild()),
            new ResponseBudget(ResponseBudget.Default),
            new RecordingStdErr());

        // sessions_list is the first call of a client, so the mode is there before any answer could be
        // misunderstood as an empty result.
        strict.Describe().MapFallback.ShouldBeFalse();
        strict.Get(null).Session.MapFallback.ShouldBeFalse();
    }

    private (IWorkspaceSession Session, SymbolQuery Symbols) Query(bool mapFallback)
    {
        var services = new TestServices();
        var session = new WorkspaceSession(_root, services, new ProjectQuery(new MsBuild()), mapFallback);
        return (session, new SymbolQuery(services, session, new MapIndex(_root, services)));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temporary directory is harmless.
        }
    }
}
