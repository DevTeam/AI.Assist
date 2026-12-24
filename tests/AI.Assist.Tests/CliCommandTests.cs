using System.Diagnostics;
using System.Text;
using AI.Assist.Abstractions;
using AI.Assist.Common;
using AI.Assist.Cli;
using AI.Assist.Core;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The commands of <c>ai-assist</c> driven in-process over a temporary repository: the object graph of
/// the tool is assembled here with a console that captures the two streams, so a test can assert on exit
/// codes and on what a command said without starting a process for every command. The MCP checks that a
/// test cannot see from inside the process run the built executable as a client does.
/// </summary>
public sealed class CliCommandTests : IDisposable
{
    private readonly TempRepo _repo = new TempRepo();
    private readonly TestServices _services = new TestServices();
    private readonly RecordingConsole _console = new RecordingConsole();
    private readonly RecordingMcp _mcp = new RecordingMcp();
    private readonly RepositoryLocator _locator;
    private readonly Commands _commands;

    public CliCommandTests()
    {
        _locator = new RepositoryLocator(_services);
        _commands = new Commands(_services, _locator, _console);
    }

    public void Dispose()
    {
        // Git marks its object files read-only, and a plain recursive delete of them fails on Windows.
        ClearReadOnly(_repo.Root);
        _repo.Dispose();
    }

    private static void ClearReadOnly(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var path in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }
    }

    // ---------------------------------------------------------------- usage and exit codes

    [Fact]
    public void ShouldPrintTheUsageAndExitWithTwoWhenNoCommandIsGiven()
    {
        Run().ShouldBe(2);
        _console.Out.ShouldContain("Usage: dotnet ai-assist");
    }

    [Fact]
    public void ShouldRefuseAnUnknownCommandWithTwo()
    {
        Run("bogus").ShouldBe(2);
        _console.Error.ShouldContain("Unknown command: bogus");
    }

    [Fact]
    public void ShouldRefuseAnUnknownOptionWithTwo()
    {
        Run("status", "--nope").ShouldBe(2);
        _console.Error.ShouldContain("Unknown option: --nope");
    }

    [Theory]
    [InlineData("--root")]
    [InlineData("--budget")]
    [InlineData("--max-sessions")]
    [InlineData("--writable-root")]
    public void ShouldRefuseAnOptionWithoutAValueWithTwo(string option)
    {
        Run("status", option).ShouldBe(2);
        _console.Error.ShouldContain(option);
    }

    [Theory]
    [InlineData("--budget", "999")]
    [InlineData("--budget", "abc")]
    [InlineData("--max-sessions", "0")]
    [InlineData("--max-sessions", "-1")]
    public void ShouldRefuseAnOutOfRangeNumberWithTwo(string option, string value)
    {
        Run("status", option, value).ShouldBe(2);
        _console.Error.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void ShouldRefuseADirectoryThatDoesNotExistWithTwo()
    {
        Run("status", "--root", _repo.PathOf("nope")).ShouldBe(2);
        _console.Error.ShouldContain("No such directory");
    }

    [Fact]
    public void ShouldRefuseAllowWritesBesideSeveralRootsWithTwo()
    {
        Directory.CreateDirectory(_repo.PathOf("second"));
        Run("mcp", "--root", _repo.Root, "--root", _repo.PathOf("second"), "--allow-writes").ShouldBe(2);
        _console.Error.ShouldContain("--allow-writes names one directory");
        _mcp.Opened.ShouldBe(0);
    }

    // ---------------------------------------------------------------- init and remove

    [Fact]
    public void ShouldInstallTheGuidanceAndBeIdempotent()
    {
        _commands.Init(_repo.Root, dryRun: false).ShouldBe(0);

        foreach (var file in Installed())
        {
            _repo.Exists(file).ShouldBeTrue(file);
        }

        var first = _console.Out;
        _console.Clear();
        _commands.Init(_repo.Root, dryRun: false).ShouldBe(0);

        _console.Out.ShouldContain("Nothing to do");
        _console.Out.ShouldNotBe(first);
        _repo.Read(".agents/skills/code-map/SKILL.md").ShouldNotBeNullOrEmpty();
        _repo.Read("AGENTS.md").ShouldContain(IMapSchema.BeginMarker);
    }

    [Fact]
    public void ShouldWriteNothingInADryRunOfInit()
    {
        _commands.Init(_repo.Root, dryRun: true).ShouldBe(0);

        foreach (var file in Installed())
        {
            _repo.Exists(file).ShouldBeFalse(file);
        }

        _repo.Exists(IMapSchema.InstallManifestFileName).ShouldBeFalse();
        _console.Out.ShouldContain("install");
    }

    [Fact]
    public void ShouldNotClaimThatADryRunOfInitInstalledTheGuidance()
    {
        _commands.Init(_repo.Root, dryRun: true).ShouldBe(0);

        _console.Out.ShouldContain("Dry run");
        _console.Out.ShouldNotContain("Guidance installed.");
    }

    /// <summary>
    /// A file the tool did not write is a conflict and the command exits with 1: a file a person owns
    /// cannot be replaced by an install, and the exit code is what a script reads.
    /// </summary>
    [Fact]
    public void ShouldReportAConflictAndExitWithOneWhenAFileIsNotOwned()
    {
        _repo.Write("AGENTS.md", "my own instructions\n");
        _repo.Write(".claude/skills/code-map/SKILL.md", "# written by someone else\n");

        _commands.Init(_repo.Root, dryRun: false).ShouldBe(1);

        _console.Error.ShouldContain("does not own");
        _repo.Read(".claude/skills/code-map/SKILL.md").ShouldBe("# written by someone else\n");
        _repo.Read("AGENTS.md").ShouldContain("my own instructions");
    }

    [Fact]
    public void ShouldRemoveOnlyTheFilesItStillOwnsAndKeepAnEditedOne()
    {
        _commands.Init(_repo.Root, dryRun: false).ShouldBe(0);
        _repo.Write(".agents/skills/code-map/SKILL.md", "# My own skill\n");

        _console.Clear();
        _commands.Remove(_repo.Root, dryRun: false).ShouldBe(0);

        _console.Out.ShouldContain("keep .agents/skills/code-map/SKILL.md");
        _repo.Read(".agents/skills/code-map/SKILL.md").ShouldBe("# My own skill\n");
        _repo.Exists(".claude/skills/code-map/SKILL.md").ShouldBeFalse();
        _repo.Exists("AGENTS.md").ShouldBeFalse();
        _repo.Exists("CLAUDE.md").ShouldBeFalse();
    }

    [Fact]
    public void ShouldChangeNothingInADryRunOfRemove()
    {
        _commands.Init(_repo.Root, dryRun: false).ShouldBe(0);
        _repo.Write(".agents/skills/code-map/SKILL.md", "# My own skill\n");

        _console.Clear();
        _commands.Remove(_repo.Root, dryRun: true).ShouldBe(0);

        _console.Out.ShouldContain("remove .claude/skills/code-map/SKILL.md");
        _repo.Exists(".claude/skills/code-map/SKILL.md").ShouldBeTrue();
        _repo.Exists(".agents/skills/code-map/SKILL.md").ShouldBeTrue();
        _repo.Exists(IMapSchema.InstallManifestFileName).ShouldBeTrue();
    }

    [Fact]
    public void ShouldReportNothingToRemoveWithoutAManifest()
    {
        _commands.Remove(_repo.Root, dryRun: false).ShouldBe(0);
        _console.Out.ShouldContain("no install manifest");
    }

    // ---------------------------------------------------------------- status, publish, verify

    [Fact]
    public void ShouldReportMissingWorkDirectoriesAndSnapshot()
    {
        _commands.Status(_repo.Root).ShouldBe(0);

        _console.Out.ShouldContain("Work directories: none");
        _console.Out.ShouldContain("Snapshot:   missing");
    }

    [Fact]
    public void ShouldExitWithOneWhenThereIsNothingToPublishAndWhenThereIsNoSnapshotToVerify()
    {
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(1);
        _console.Error.ShouldContain("No work directories found");

        _console.Clear();
        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("No snapshot found");
    }

    [Fact]
    public void ShouldPublishTheWorkDirectoryAndThenVerifyItFresh()
    {
        WriteWorkDirectory("App");

        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);
        _console.Out.ShouldContain("Published 1 projects");

        foreach (var file in new[]
                 {
                     ".ai/MAP.md", ".ai/files.ndjson", ".ai/MANIFEST.json", ".ai/AGENTS.block.md",
                     ".ai/symbols/App.ndjson"
                 })
        {
            _repo.Exists(file).ShouldBeTrue(file);
        }

        var manifest = _services.SnapshotWriter.Read(_repo.Root);
        manifest.ShouldNotBeNull();
        manifest.Revision.ShouldBe("nogit");
        manifest.Projects.ShouldHaveSingleItem().Project.ShouldBe("App");

        _console.Clear();
        _commands.Verify(_repo.Root).ShouldBe(0);
        _console.Out.ShouldContain("The snapshot is fresh");

        _console.Clear();
        _commands.Status(_repo.Root).ShouldBe(0);
        _console.Out.ShouldContain("App: 1 files, 1 declarations");
        _console.Out.ShouldContain("State:      fresh");
    }

    [Fact]
    public void ShouldPublishTheDiFactsAndReportThemIntoTheSnapshot()
    {
        WriteWorkDirectory("App", withFacts: true);

        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);

        _repo.Exists(".ai/di/App.ndjson").ShouldBeTrue();
        var manifest = _services.SnapshotWriter.Read(_repo.Root);
        manifest!.DiFiles.ShouldBe(new[] { "di/App.ndjson" });
        manifest.Projects[0].Di.Length.ShouldBe(64);
        manifest.Projects[0].DiEntries.ShouldBe(3);

        _console.Clear();
        _commands.Verify(_repo.Root).ShouldBe(0);
    }

    [Fact]
    public void ShouldReportStaleWhenTheSnapshotHasAnotherFingerprint()
    {
        WriteWorkDirectory("App");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);

        // A rebuild of the same project with other sources and the same revision: the revision check
        // cannot see it, so the fingerprint is what answers.
        WriteWorkDirectory("App", fingerprint: "ffffffffffffffff");
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("stale");

        _console.Clear();
        _commands.Status(_repo.Root).ShouldBe(0);
        _console.Out.ShouldContain("State:      stale");
    }

    [Fact]
    public void ShouldReportStaleWhenAProjectOfTheSnapshotIsGone()
    {
        WriteWorkDirectory("App");
        WriteWorkDirectory("Other");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);

        Directory.Delete(_repo.PathOf("src/Other/obj"), recursive: true);
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("stale");
    }

    [Fact]
    public void ShouldReportStaleWhenTheSnapshotHasAnotherSchemaVersion()
    {
        WriteWorkDirectory("App");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);

        var path = _repo.PathOf(".ai/" + IMapSchema.SolutionManifestFileName);
        var manifest = _services.NdJson.Read<SolutionManifest>(path)[0];
        manifest.SchemaVersion = IMapSchema.SchemaVersion - 1;
        _services.NdJson.WriteText(path, _services.NdJson.Serialize(manifest) + "\n");
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("schema version");
    }

    [Fact]
    public void ShouldReportStaleWhenTheDiFactsDifferFromTheSnapshot()
    {
        WriteWorkDirectory("App", withFacts: true);
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);

        // Another build of the project replaced the facts: the map is the same, the composition is not.
        var other = new DiFacts { GeneratorVersion = "2.5.11", Assembly = "App" };
        other.Setups.Add(new DiSetup { Composition = "App.Composition" });
        other.Roots.Add(new DiRoot { Composition = "App.Composition", Name = "Root", Type = "App.Class1", IsPublic = true });
        WriteFacts("src/App/obj/ai/App/di.ndjson", other);
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("App");
        _console.Error.ShouldContain("differ from the snapshot");
    }

    [Fact]
    public void ShouldCutThePublishedMapAtTheBudget()
    {
        WriteWorkDirectory("App", symbols: 40);

        _commands.Publish(_repo.Root, 1000, "1.0.0").ShouldBe(0);
        _console.Out.ShouldContain("MAP.md was cut at its budget");

        var map = _repo.Read(".ai/" + IMapSchema.MapFileName);
        map.Length.ShouldBeLessThanOrEqualTo(1000);
        map.ShouldContain("budget");

        // The full list is kept in the symbol file whatever the budget did to the overview.
        _repo.Read(".ai/symbols/App.ndjson").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(40);

        var manifest = _services.SnapshotWriter.Read(_repo.Root);
        manifest!.MapChars.ShouldBeLessThanOrEqualTo(1000);
    }

    [Fact]
    public void ShouldNotCutASmallMapAtTheDefaultBudget()
    {
        WriteWorkDirectory("App", symbols: 3);

        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);
        _console.Out.ShouldNotContain("was cut");
        _repo.Read(".ai/" + IMapSchema.MapFileName).Length.ShouldBeLessThanOrEqualTo(IMapSchema.MapBudget);
    }

    // ---------------------------------------------------------------- root resolution

    [Fact]
    public void ShouldResolveTheRepositoryRootFromASubdirectoryAndKeepCanonicalSlashes()
    {
        var nested = _repo.PathOf("src/deep/nested");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(_repo.PathOf(".git"));

        var root = _locator.FindRoot(nested);

        root.ShouldBe(_services.Paths.Canonicalize(_repo.Root));
        root.ShouldNotContain("\\");
    }

    [Fact]
    public void ShouldResolveTheRootByASolutionFileWhenThereIsNoGit()
    {
        _repo.Write("App.slnx", "<Solution></Solution>");
        var nested = _repo.PathOf("src");
        Directory.CreateDirectory(nested);

        _locator.FindRoot(nested).ShouldBe(_services.Paths.Canonicalize(_repo.Root));
    }

    [Fact]
    public void ShouldUseADirectoryWithoutMarkersAsIs()
    {
        var nested = _repo.PathOf("plain");
        Directory.CreateDirectory(nested);

        _locator.FindRoot(nested).ShouldBe(_services.Paths.Canonicalize(nested));
    }

    [Fact]
    public void ShouldRunACommandFromAnotherRoot()
    {
        var other = Path.Combine(_repo.Root, "other");
        Directory.CreateDirectory(other);

        Run("status", "--root", other).ShouldBe(0);
        _console.Out.ShouldContain("Repository: " + _services.Paths.Canonicalize(other));
        _location = other;
    }

    // ---------------------------------------------------------------- mcp command line

    [Fact]
    public void ShouldServeTheRepositoryRootOfTheCurrentDirectoryWithTheCapAndTheFallbackWhenNoRootIsNamed()
    {
        var nested = _repo.PathOf("src/Sub");
        Directory.CreateDirectory(nested);
        _repo.Write("Sample.slnx", "<Solution></Solution>");
        _location = nested;

        Run("mcp", "--max-sessions", "5", "--no-map-fallback").ShouldBe(0);

        var plan = _mcp.Last.ShouldNotBeNull();
        plan.Roots.ShouldHaveSingleItem();
        plan.Roots[0].Root.ShouldBe(_services.Paths.Canonicalize(_repo.Root));
        plan.Roots[0].MayWrite.ShouldBeFalse();
        plan.MaxSessions.ShouldBe(5);
        plan.MapFallback.ShouldBeFalse();
        _mcp.LastBudget.ShouldBe(ResponseBudget.Default);
    }

    [Fact]
    public void ShouldKeepAllowWritesForTheCurrentDirectoryWhenNoRootIsNamed()
    {
        _repo.Write("Sample.slnx", "<Solution></Solution>");
        _location = _repo.Root;

        Run("mcp", "--allow-writes").ShouldBe(0);

        var plan = _mcp.Last.ShouldNotBeNull();
        plan.Roots[0].MayWrite.ShouldBeTrue();
        plan.Roots[0].Root.ShouldBe(_services.Paths.Canonicalize(_repo.Root));
    }

    [Fact]
    public void ShouldSkipMissingWritableRootAndKeepReadableSession()
    {
        _repo.Write("Sample.slnx", "<Solution></Solution>");
        Run("mcp", "--writable-root", _repo.PathOf("missing"), "--root", _repo.Root, "--root", _repo.PathOf("missing-last")).ShouldBe(0);
        _console.Error.ShouldContain("missing");
        var root = _mcp.Last.ShouldNotBeNull().Roots.Single();
        root.Root.ShouldBe(_services.Paths.Canonicalize(_repo.Root));
        root.MayWrite.ShouldBeFalse();
    }

    [Fact]
    public void ShouldPassTheBudgetToTheServerAndResolveEveryRoot()
    {
        // A second repository of its own: a directory under the first one would resolve to the root of the
        // solution file above it and the plan would hold one root, not two.
        using var other = new TempRepo();
        Directory.CreateDirectory(_repo.PathOf("src"));
        _repo.Write("Sample.slnx", "<Solution></Solution>");

        Run("mcp", "--root", _repo.PathOf("src"), "--writable-root", other.Root, "--max-sessions", "2", "--budget", "20000").ShouldBe(0);

        var plan = _mcp.Last.ShouldNotBeNull();
        plan.MaxSessions.ShouldBe(2);
        plan.MapFallback.ShouldBeTrue();
        _mcp.LastBudget.ShouldBe(20000);
        plan.Roots.Count.ShouldBe(2);
        plan.Roots[0].Root.ShouldBe(_services.Paths.Canonicalize(_repo.Root));
        plan.Roots[0].MayWrite.ShouldBeFalse();
        plan.Roots[1].Root.ShouldBe(_services.Paths.Canonicalize(other.Root));
        plan.Roots[1].MayWrite.ShouldBeTrue();
    }

    [Fact]
    public void ShouldRefuseAMissingRootOfMcpWithTwoWithoutStartingTheServer()
    {
        Run("mcp", "--root", _repo.PathOf("nope")).ShouldBe(2);
        _console.Error.ShouldContain("No such directory");
        _mcp.Last.ShouldBeNull();
    }

    /// <summary>
    /// The executable of the tool, started the way a client starts it from a subdirectory, with no
    /// <c>--root</c> and with both flags that used to be dropped on that path. The test drives the real
    /// process because the command line reads the current directory of the process and no object can
    /// change that from the inside.
    /// </summary>
    [Fact]
    public void ShouldStartTheRealMcpServerFromASubdirectoryWithTheFlagsOfTheDefaultRoot()
    {
        var nested = Path.Combine(_repo.Root, "src", "Sub");
        Directory.CreateDirectory(nested);
        _repo.Write("Sample.slnx", "<Solution></Solution>");

        var sessions = CallMcp(
            nested,
            "mcp --max-sessions 1 --no-map-fallback",
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"sessions_list\",\"arguments\":{}}}",
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"find_symbol\",\"arguments\":{\"query\":\"Class1\"}}}");

        sessions.ShouldContain("\"maxSessions\":1");
        sessions.ShouldContain("\"mapFallback\":false");
        sessions.ShouldContain(_services.Paths.Canonicalize(_repo.Root));
        sessions.ShouldContain("\"tier\":\"refused\"");
        sessions.ShouldContain("--no-map-fallback");
    }

    // ---------------------------------------------------------------- snapshot freshness in a real repository

    /// <summary>
    /// A snapshot committed after <c>publish</c> is fresh: the commit changed <c>.ai/</c> and nothing
    /// else. The check used to compare the stored revision with HEAD, so every committed snapshot was
    /// stale the moment it was committed, and publishing again could never satisfy it.
    /// </summary>
    [Fact]
    public void ShouldTreatASnapshotCommittedSincePublishAsFresh()
    {
        InitGitRepository();
        WriteWorkDirectory("App");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);

        Git("add", ".ai");
        Git("commit", "-m", "publish snapshot");
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(0, _console.Error);
        _console.Out.ShouldContain("The snapshot is fresh");

        _console.Clear();
        _commands.Status(_repo.Root).ShouldBe(0);
        _console.Out.ShouldContain("State:      fresh");
    }

    /// <summary>A change of the code after publish is stale, whether it is committed or not.</summary>
    [Fact]
    public void ShouldReportStaleWhenTheSourceChangedAfterPublish()
    {
        InitGitRepository();
        WriteWorkDirectory("App");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);
        Git("add", ".ai");
        Git("commit", "-m", "publish snapshot");

        // A commit of the source, with a new build of the map: the revision and the fingerprint both changed.
        _repo.Write("src/App/Class1.cs", "namespace App; public class Class1 { public int Value { get; set; } public int Other { get; set; } }\n");
        Git("add", "src/App/Class1.cs");
        Git("commit", "-m", "change source");
        WriteWorkDirectory("App", fingerprint: "222222222222222222");
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("stale");

        _console.Clear();
        _commands.Status(_repo.Root).ShouldBe(0);
        _console.Out.ShouldContain("State:      stale");
    }

    /// <summary>
    /// A dirty work tree outside <c>.ai/</c> makes the revision dirty; a change only inside <c>.ai/</c>
    /// does not, because <c>publish</c> itself writes there.
    /// </summary>
    [Fact]
    public void ShouldNotCountTheSnapshotDirectoryAsADirtyChange()
    {
        InitGitRepository();
        WriteWorkDirectory("App");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);
        Git("add", ".ai");
        Git("commit", "-m", "publish snapshot");
        var head = Git("rev-parse", "HEAD").Trim();

        _locator.Revision(_repo.Root).ShouldBe(head);

        // A hand edit of a snapshot file is not a change of the code the snapshot describes.
        File.AppendAllText(_repo.PathOf(".ai/" + IMapSchema.MapFileName), "tampered\n");
        _locator.Revision(_repo.Root).ShouldBe(head);
        _console.Clear();
        _commands.Verify(_repo.Root).ShouldBe(0, _console.Error);

        // A change outside the snapshot is a dirty revision and a stale snapshot.
        File.AppendAllText(_repo.PathOf("readme.txt"), "changed\n");
        _locator.Revision(_repo.Root).ShouldBe(head + "-dirty");
        _console.Clear();
        _commands.Verify(_repo.Root).ShouldBe(1);
    }

    /// <summary>
    /// A commit of an unrelated file also moves HEAD, and the snapshot then describes another commit:
    /// that is stale, because the map cannot tell what the commit changed.
    /// </summary>
    [Fact]
    public void ShouldReportStaleWhenACommitOutsideTheSnapshotFollowedPublish()
    {
        InitGitRepository();
        WriteWorkDirectory("App");
        _commands.Publish(_repo.Root, IMapSchema.MapBudget, "1.0.0").ShouldBe(0);
        Git("add", ".ai");
        Git("commit", "-m", "publish snapshot");

        _repo.Write("readme.txt", "two lines\nsecond\n");
        Git("add", "readme.txt");
        Git("commit", "-m", "unrelated");
        _console.Clear();

        _commands.Verify(_repo.Root).ShouldBe(1);
        _console.Error.ShouldContain("stale");
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The directory the command is started in; every run but the one of the default root uses the repository.</summary>
    private string _location = string.Empty;

    private int Run(params string[] args)
    {
        var previous = Environment.CurrentDirectory;
        Environment.CurrentDirectory = _location.Length == 0 ? _repo.Root : _location;
        try
        {
            var line = new CommandLine(
                _commands,
                _locator,
                _services,
                new NoWatcherFactory(),
                _mcp,
                _console);
            return line.Run(args);
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    private static string[] Installed() =>
    [
        ".agents/skills/code-map/SKILL.md",
        ".agents/skills/code-map/references/format.md",
        ".agents/skills/code-map/references/protocol.md",
        ".claude/skills/code-map/SKILL.md",
        ".claude/skills/code-map/references/format.md",
        ".claude/skills/code-map/references/protocol.md",
        "AGENTS.md",
        "CLAUDE.md",
        IMapSchema.InstallManifestFileName
    ];

    /// <summary>
    /// Writes the work directory of one project the way a build leaves it: a manifest, a symbol file and a
    /// file card. The fingerprint is a parameter so a test can change the inputs without another build.
    /// </summary>
    private void WriteWorkDirectory(
        string project,
        string fingerprint = "111111111111111111",
        int symbols = 1,
        bool withFacts = false)
    {
        var directory = _services.MapWriter.WorkDirectory(_repo.PathOf("src/" + project), project);
        var result = new IndexResult
        {
            Project = project,
            ProjectPath = "src/" + project + "/" + project + ".csproj",
            Role = IMapRoles.Source,
            Fingerprint = fingerprint,
            Revision = "nogit"
        };

        if (withFacts)
        {
            var facts = new DiFacts { GeneratorVersion = "2.5.11", Assembly = project };
            facts.Setups.Add(new DiSetup { Composition = project + ".Composition" });
            facts.Roots.Add(new DiRoot { Composition = project + ".Composition", Name = "Root", Type = project + ".Class1", IsPublic = true });
            facts.Bindings.Add(new DiBinding
            {
                Composition = project + ".Composition",
                Id = 1,
                Contracts = new[] { project + ".Class1" },
                Lifetime = "Singleton",
                Implementation = project + ".Class1",
                Source = "constructor"
            });
            WriteFacts("src/" + project + "/obj/ai/" + project + "/di.ndjson", facts);
            var factsRequest = new IndexRequest(_services.Paths)
            {
                ProjectName = project,
                FactsPath = _repo.PathOf("src/" + project + "/obj/ai/" + project + "/di.ndjson")
            };
            result.DiFacts = _services.DiFacts.Read(factsRequest);
            result.DiFacts.HasFacts.ShouldBeTrue();
        }

        for (var i = 0; i < symbols; i++)
        {
            result.Symbols.Add(new SymbolEntry
            {
                Id = "T:" + project + ".Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Name = "Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Namespace = project,
                Kind = "class",
                Signature = "public class Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Accessibility = "public",
                File = "src/" + project + "/Type" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".cs",
                Span = "1:1-2:2",
                Project = project
            });
        }

        result.Files.Add(new FileCard
        {
            Path = "src/" + project + "/Class1.cs",
            Role = IMapRoles.Source,
            Project = project,
            Sha256 = new string('a', 64),
            Bytes = 10,
            Lines = 1,
            PublicSymbols = symbols,
            Summary = "Class1"
        });

        Directory.CreateDirectory(directory);
        _services.MapWriter.Write(directory, result, "1.0.0");
    }

    private void WriteFacts(string relative, DiFacts facts)
    {
        _repo.Write(relative, new DiFactsWriter(_services.NdJson, _services.Hashing).Render(facts));
    }

    /// <summary>
    /// A Git repository with one commit of the sources and an ignored <c>obj/</c>, the state a working
    /// copy is in before a build. The identity is passed on the command line: a test machine has none.
    /// </summary>
    private void InitGitRepository()
    {
        _repo.Write(".gitignore", "obj/\nbin/\n");
        _repo.Write("readme.txt", "one line\n");
        _repo.Write("src/App/Class1.cs", "namespace App; public class Class1 { public int Value { get; set; } }\n");
        Git("init", "--quiet", "--initial-branch=main");
        Git("add", "-A");
        Git("commit", "-q", "-m", "initial");
    }

    private string Git(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = _repo.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in new[] { "-c", "user.name=AI.Assist", "-c", "user.email=ai-assist@example.com", "-c", "commit.gpgsign=false" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(30000).ShouldBeTrue();
        process.ExitCode.ShouldBe(0, "git " + string.Join(" ", arguments) + " failed: " + error + output);
        return output;
    }

    /// <summary>Runs a JSON-RPC exchange against the built executable and returns its standard output.</summary>
    private string CallMcp(string workingDirectory, string arguments, params string[] requests)
    {
        var executable = CliExecutable.File;
        File.Exists(executable).ShouldBeTrue(executable);

        var startInfo = new ProcessStartInfo(executable)
        {
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        using var process = Process.Start(startInfo)!;
        var standardError = process.StandardError.ReadToEndAsync();
        var standardOutput = new StringBuilder();
        var standardOutputReader = process.StandardOutput;
        var reader = Task.Run(() =>
        {
            string? line;
            while ((line = standardOutputReader.ReadLine()) != null)
            {
                lock (standardOutput)
                {
                    standardOutput.AppendLine(line);
                }
            }
        });

        process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"ai-assist-test\",\"version\":\"1.0.0\"}}}");
        process.StandardInput.WriteLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        foreach (var request in requests)
        {
            process.StandardInput.WriteLine(request);
        }

        process.StandardInput.Flush();

        // The client waits for the answers before it closes the input: a server that reads a closed
        // stream at its start has nothing to answer.
        // Every request gets exactly one answer; the notification gets none, so the handshake is one
        // line and each call adds one more.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        var wanted = 1 + requests.Length;
        while (DateTime.UtcNow < deadline)
        {
            lock (standardOutput)
            {
                if (standardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length >= wanted)
                {
                    break;
                }
            }

            Thread.Sleep(25);
        }

        process.StandardInput.Close();
        process.WaitForExit(30000).ShouldBeTrue("the MCP server did not stop");
        reader.Wait(5000).ShouldBeTrue();
        process.ExitCode.ShouldBe(0, standardError.Result);
        return standardOutput.ToString();
    }

    /// <summary>A console that keeps what a command wrote, so a test asserts on two streams separately.</summary>
    private sealed class RecordingConsole : IConsole
    {
        private readonly StringBuilder _out = new();
        private readonly StringBuilder _error = new();

        public string Out => _out.ToString();

        public string Error => _error.ToString();

        public void WriteLine(string text) => _out.AppendLine(text);

        public void WriteError(string text) => _error.AppendLine(text);

        public void Clear()
        {
            _out.Clear();
            _error.Clear();
        }
    }

    /// <summary>A server of the command line that remembers the plan it was asked to serve.</summary>
    private sealed class RecordingMcp : IMcpServers
    {
        public SessionPlan? Last { get; private set; }

        public int LastBudget { get; private set; }

        public int Opened { get; private set; }

        public int Serve(string root) => Record(SessionPlan.Single(root, false), ResponseBudget.Default);

        public int Serve(string root, bool allowWrites) => Record(SessionPlan.Single(root, allowWrites), ResponseBudget.Default);

        public int Serve(string root, bool allowWrites, int budget) => Record(SessionPlan.Single(root, allowWrites), budget);

        public int Serve(SessionPlan plan, int budget) => Record(plan, budget);

        private int Record(SessionPlan plan, int budget)
        {
            Last = plan;
            LastBudget = budget;
            Opened++;
            return 0;
        }
    }

    /// <summary>A watcher that refuses to start: a test of the command line must never watch a repository.</summary>
    private sealed class RecordingWatcher : IWatcher
    {
        public int Run(bool verbose) => 0;
    }

    private sealed class NoWatcherFactory : IWatcherFactory
    {
        public IWatcher Create(string root) => new RecordingWatcher();
    }
}
