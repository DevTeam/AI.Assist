using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// The install writes into a repository a person works in, so it must be boring: the same run twice
/// changes nothing, a hand-edited file is kept, and a removal never touches someone else's text.
/// </summary>
public class AgentsInstallerTests
{
    private const string Block = """
        # Code map

        <!-- ai-assist: begin (generated, do not edit) -->

        Read `.ai/MAP.md`.

        <!-- ai-assist: end -->
        """;

    private readonly TestServices _services = new TestServices();

    private Dictionary<string, string> Files() => new(StringComparer.Ordinal)
    {
        [".agents/skills/code-map/SKILL.md"] = "# Skill\n"
    };

    private IAgentsInstaller InstallerAt(TempRepo repo) => _services.Installers.Create(repo.Root);

    [Fact]
    public void ShouldInstallOnceAndThenReportKeep()
    {
        using var repo = new TempRepo();
        var installer = InstallerAt(repo);

        var first = installer.Install(Files(), Block, false, out var conflicts);
        first.ShouldContain(change => change.Action == "install" && change.Path == "AGENTS.md");
        conflicts.ShouldBeEmpty();

        var second = installer.Install(Files(), Block, false, out conflicts);
        conflicts.ShouldBeEmpty();
        second.ShouldAllBe(change => change.Action == "keep");
    }

    [Fact]
    public void ShouldNotRepeatTheHeadingOfTheBlock()
    {
        using var repo = new TempRepo();
        var installer = InstallerAt(repo);
        installer.Install(Files(), Block, false, out _);
        installer.Install(Files(), Block, false, out _);

        var text = repo.Read("AGENTS.md");
        text.Split("# Code map").Length.ShouldBe(2);
    }

    [Fact]
    public void ShouldKeepAHandEditedFile()
    {
        using var repo = new TempRepo();
        var installer = InstallerAt(repo);
        installer.Install(Files(), Block, false, out _);

        repo.Write(".agents/skills/code-map/SKILL.md", "# My own skill\n");
        var changes = installer.Install(Files(), Block, false, out var conflicts);

        conflicts.ShouldHaveSingleItem().ShouldContain("does not own");
        changes.ShouldNotContain(change => change.Action == "update" && change.Path.Contains("SKILL", StringComparison.Ordinal));
        repo.Read(".agents/skills/code-map/SKILL.md").ShouldBe("# My own skill\n");
    }

    [Fact]
    public void ShouldNotChangeAnythingInADryRun()
    {
        using var repo = new TempRepo();
        var installer = InstallerAt(repo);

        var changes = installer.Install(Files(), Block, true, out _);

        changes.ShouldNotBeEmpty();
        repo.Exists("AGENTS.md").ShouldBeFalse();
        repo.Exists(".agents/skills/code-map/SKILL.md").ShouldBeFalse();
    }

    [Fact]
    public void ShouldRemoveTheBlockAndTheHeadingButKeepTheNotes()
    {
        using var repo = new TempRepo();
        var installer = InstallerAt(repo);
        installer.Install(Files(), Block, false, out _);
        File.AppendAllText(repo.PathOf("AGENTS.md"), "\nMy own note.\n");

        var owned = new List<string>(installer.ReadManifest().Keys);
        installer.Remove(owned, Block, false);

        installer.ReadManifest().ShouldBeEmpty();
        repo.Exists(".agents/skills/code-map/SKILL.md").ShouldBeFalse();
        repo.Read("AGENTS.md").ShouldBe("My own note.\n");
    }

    [Fact]
    public void ShouldNotTakeOverAHandEditedFileAfterRemove()
    {
        using var repo = new TempRepo();
        var installer = InstallerAt(repo);
        installer.Install(Files(), Block, false, out _);

        // The user changed the file, then removed the tool: the file stays theirs, including the
        // manifest entry, so a later install cannot overwrite it as if the tool had written it.
        repo.Write(".agents/skills/code-map/SKILL.md", "# My own skill\n");
        var owned = new List<string>(installer.ReadManifest().Keys);
        var removed = installer.Remove(owned, Block, false);

        removed.ShouldContain(change => change.Action == "keep" && change.Path == ".agents/skills/code-map/SKILL.md");
        installer.ReadManifest().ShouldBeEmpty();
        repo.Read(".agents/skills/code-map/SKILL.md").ShouldBe("# My own skill\n");

        var changes = installer.Install(Files(), Block, false, out var conflicts);

        conflicts.ShouldHaveSingleItem().ShouldContain("does not own");
        changes.ShouldNotContain(change => change.Action == "update" && change.Path.Contains("SKILL", StringComparison.Ordinal));
        repo.Read(".agents/skills/code-map/SKILL.md").ShouldBe("# My own skill\n");
    }

    [Fact]
    public void ShouldRefuseAHalfWrittenBlock()
    {
        using var repo = new TempRepo();
        repo.Write("AGENTS.md", IMapSchema.BeginMarker + "\nno end\n");
        var installer = InstallerAt(repo);

        var changes = installer.Install(Files(), Block, true, out _);

        changes.ShouldContain(change => change.Action == "skip" && change.Path == "AGENTS.md");
    }

    [Fact]
    public void ShouldFindTheMapOfEveryProject()
    {
        using var repo = new TempRepo();
        var first = _services.MapWriter.WorkDirectory(repo.PathOf("src/First"), "First");
        var second = _services.MapWriter.WorkDirectory(repo.PathOf("src/Second"), "Second");
        foreach (var directory in new[] { first, second })
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, IMapSchema.ProjectManifestFileName), "{\"project\":\"x\"}");
        }

        // A map of a project inside a nested folder is still a map of this repository.
        var found = _services.MapWriter.EnumerateWorkDirectories(repo.Root);

        found.Count.ShouldBe(2);
        found.Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ShouldBe(new[] { "First", "Second" });
    }
}
