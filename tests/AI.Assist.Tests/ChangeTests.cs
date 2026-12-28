using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The changes a session can make: a preview that writes nothing, an apply that writes exactly what was
/// previewed, and the refusals that keep a plan from writing something nobody saw.
/// </summary>
public class ChangeTests : IDisposable
{
    private const string Source =
        "namespace Fresh\n"
        + "{\n"
        + "    public sealed class Hello\n"
        + "    {\n"
        + "        public string Text()\n"
        + "        {\n"
        + "            return \"hi\";\n"
        + "        }\n"
        + "    }\n"
        + "\n"
        + "    public static class Uses\n"
        + "    {\n"
        + "        public static string Twice()\n"
        + "        {\n"
        + "            var hello = new Hello();\n"
        + "            return hello.Text() + hello.Text();\n"
        + "        }\n"
        + "    }\n"
        + "}\n";

    private readonly List<string> _roots = new();

    [Fact]
    public void RefactoringPlansCompileBeforeAnyWrite()
    {
        var root = Directory("Fresh", """
            using System.Text;
            using System;
            namespace Fresh;
            public class Service
            {
                public void Run()
                {
                    Console.WriteLine(42);
                }
            }
            public class Extra {}
            """);
        File.WriteAllText(Path.Combine(root, "Target.cs"), "namespace Fresh;\n");
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None);
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var changes = new ChangeQuery(services, session, symbols, new ChangePlans());
        foreach (var preview in new[]
        {
            changes.Refactor("extract_method", "Hello.cs", "Print", "", 8, 8, default),
            changes.Refactor("move_type", "Hello.cs", "Target.cs", "Extra", 0, 0, default),
            changes.Refactor("organize_usings", "Hello.cs", "", "", 0, 0, default),
            changes.Refactor("change_signature", "Hello.cs", "int count = 1", "M:Fresh.Service.Run", 0, 0, default)
        })
        {
            preview.PlanId.ShouldNotBeEmpty(preview.Kind + " " + preview.Reason);
            preview.Count.ShouldBeGreaterThan(0);
            changes.Validate(preview.PlanId).Valid.ShouldBeTrue();
        }
        var conflict = changes.Refactor("change_signature", "Hello.cs", "Missing count = null", "M:Fresh.Service.Run", 0, 0, default);
        conflict.PlanId.ShouldBeEmpty();
        File.ReadAllText(Path.Combine(root, "Target.cs")).ShouldBe("namespace Fresh;\n");
    }

    [Fact]
    public void RenameFollowsContractsAndKeepsInferredTypes()
    {
        var root = Directory("Fresh", """
            public interface I { void Run(); }
            public class B : I { public virtual void Run() {} }
            public class D : B { public override void Run() {} }
            public class C { void Test() { var x = new D(); x.Run(); } }
            """);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None);
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var changes = new ChangeQuery(services, session, symbols, new ChangePlans());
        var local = symbols.At("Hello.cs", 4, 36).Symbol.ShouldNotBeNull();
        local.Name.ShouldBe("x");
        var localRename = changes.Rename(local.Id, "instance");
        localRename.Count.ShouldBe(2, localRename.Reason);
        var contract = changes.Rename("M:I.Run", "Execute");
        contract.Count.ShouldBe(4, contract.Reason);
        var type = changes.Rename("T:D", "Derived");
        type.Count.ShouldBe(2, type.Reason);
        type.Edits.ShouldAllBe(edit => edit.Before != "var");
    }

    [Fact]
    public void ReloadDetectsNewSourcesWithoutTouchingExistingFiles()
    {
        var root = Directory("Fresh", Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None);
        var generation = session.Generation;
        File.AppendAllText(Path.Combine(root, "Hello.cs"), "\nclass ExistingFileAddition {}");
        session.RefreshSources();
        session.Generation.ShouldBeGreaterThan(generation);
        session.LoadedProjects.Single().Compilation!.GetTypeByMetadataName("ExistingFileAddition").ShouldNotBeNull();
        var before = session.Generation;
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        File.WriteAllText(Path.Combine(root, "Added.cs"), "class Added { Missing value; }");
        symbols.Diagnostics(null, 20).Stale.ShouldBeTrue();
        session.Load("Fresh", CancellationToken.None);
        session.Generation.ShouldBeGreaterThan(before);
        session.LoadedProjects.Single().Compilation!.GetTypeByMetadataName("Added").ShouldNotBeNull();
    }

    [Fact]
    public void ShouldPreviewEveryWrittenFormOfTheName()
    {
        var (changes, _) = Loaded();

        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        preview.Tier.ShouldBe(SessionTiers.Compilation, preview.Reason);
        preview.NoChanges.ShouldBeFalse();
        preview.Old.ShouldBe("Text");
        preview.New.ShouldBe("Label");

        // The declaration and both uses: three written forms, and a rename that missed one would leave
        // code that no longer compiles.
        preview.Count.ShouldBe(3);
        preview.Edits.ShouldAllBe(edit => edit.Before == "Text");
        preview.Edits.ShouldAllBe(edit => edit.After == "Label");
        preview.Edits.ShouldAllBe(edit => edit.File == "Hello.cs");
        preview.PlanId.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void ShouldWriteNoFileInAPreview()
    {
        var (changes, root) = Loaded();
        var before = File.ReadAllText(Path.Combine(root, "Hello.cs"));

        changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        // A preview that touched the file would be a change nobody agreed to; the whole point of the
        // plan is that the write happens in a separate, checkable call.
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldBe(before);
    }

    [Fact]
    public void ShouldApplyExactlyWhatWasPreviewed()
    {
        var (changes, root) = Loaded();
        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        var applied = changes.Apply(preview.PlanId);

        applied.Applied.ShouldBeTrue(applied.Reason);
        applied.Edits.ShouldBe(3);
        applied.Files.ShouldBe(1);

        var text = File.ReadAllText(Path.Combine(root, "Hello.cs"));
        text.ShouldContain("public string Label()");
        text.ShouldContain("hello.Label() + hello.Label()");
        text.ShouldNotContain("Text(");
    }

    [Fact]
    public void ShouldNotApplyTheSamePlanTwice()
    {
        var (changes, _) = Loaded();
        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");
        changes.Apply(preview.PlanId).Applied.ShouldBeTrue();

        var again = changes.Apply(preview.PlanId);

        // Applying an applied plan twice is not a harmless repetition: the second call would write the
        // edits over code that already has them.
        again.Applied.ShouldBeFalse();
        again.Reason.ShouldContain("No plan");
    }

    [Fact]
    public void ShouldDistinguishEvictedAndUnknownPlans()
    {
        var plans = new ChangePlans();
        for (var i = 0; i <= 32; i++) plans.Add(new ChangePlan { PlanId = $"plan-{i}" });
        plans.Evicted("plan-0").ShouldBeTrue();
        plans.Evicted("missing").ShouldBeFalse();
        plans.Used("plan-0").ShouldBeFalse();
        plans.Find("plan-0").ShouldBeNull();
    }

    [Fact]
    public void ShouldRefuseAPlanWhoseFileChangedAfterThePreview()
    {
        var (changes, root) = Loaded();
        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        // A person edits the file between the preview and the apply. The offsets of the plan no longer
        // describe it, and the text they replace may still match, so only the state of the file catches it.
        File.AppendAllText(Path.Combine(root, "Hello.cs"), "\n// a note added later\n");

        var applied = changes.Apply(preview.PlanId);

        applied.Applied.ShouldBeFalse();
        applied.Code.ShouldBe("plan_stale");
        applied.Reason.ShouldContain("changed after the plan");
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldContain("public string Text()");
    }

    [Fact]
    public void ShouldRefuseANameThatIsNotAnIdentifier()
    {
        var (changes, _) = Loaded();

        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "not a name");

        // A rename that produced anything but one identifier would produce code that does not compile,
        // and a preview is the place to say so.
        preview.PlanId.ShouldBeEmpty();
        preview.Reason.ShouldContain("identifier");
    }

    [Fact]
    public void ShouldRefuseAKeywordAsAName()
    {
        var (changes, _) = Loaded();

        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "class");

        preview.PlanId.ShouldBeEmpty();
        preview.Reason.ShouldContain("identifier");
    }

    [Fact]
    public void ShouldSayThatARenameOfTheSameNameChangesNothing()
    {
        var (changes, _) = Loaded();

        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Text");

        preview.NoChanges.ShouldBeTrue();
        preview.PlanId.ShouldBeEmpty();
        preview.Reason.ShouldContain("already named");
    }

    [Fact]
    public void ShouldSayThatARenameNeedsALoadedProject()
    {
        var root = Directory("Fresh", Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new FailingQuery());
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var changes = new ChangeQuery(services, session, symbols, new ChangePlans());

        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        // A map holds names and spans and not the offsets a rename needs, so the answer names the call
        // that would make the rename possible.
        preview.Tier.ShouldBe(SessionTiers.Map);
        preview.Reason.ShouldContain("session_load");
        preview.PlanId.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldPreviewAndApplyAFormat()
    {
        var root = Directory("Fresh", "namespace Fresh\n{\n    public class Untidy   \n    {\n    }\n}\n\n\n");
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);
        var changes = new ChangeQuery(services, session, new SymbolQuery(services, session, new MapIndex(root, services)), new ChangePlans());

        var preview = changes.Format("Hello.cs");
        preview.NoChanges.ShouldBeFalse(preview.Reason);
        preview.Count.ShouldBe(1);

        changes.Apply(preview.PlanId).Applied.ShouldBeTrue();
        var text = File.ReadAllText(Path.Combine(root, "Hello.cs"));

        // Trailing whitespace is gone, the file ends with exactly one line break, and the code itself is
        // untouched: a formatter of this tool has no opinion about the shape of code.
        text.ShouldNotContain("Untidy   \n");
        text.ShouldEndWith("}\n");
        text.ShouldNotEndWith("}\n\n");
        text.ShouldContain("public class Untidy");
    }

    [Fact]
    public void ShouldSayThatAFormattedFileChangesNothing()
    {
        var (changes, _) = Loaded();

        var preview = changes.Format("Hello.cs");

        preview.NoChanges.ShouldBeTrue(preview.Reason);
        preview.PlanId.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldSayWhenTheFileToFormatIsUnknown()
    {
        var (changes, _) = Loaded();

        var preview = changes.Format("Nowhere.cs");

        preview.Reason.ShouldContain("Nowhere.cs");
        preview.PlanId.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRefuseAPlanItDoesNotHold()
    {
        var (changes, _) = Loaded();

        var applied = changes.Apply("no-such-plan");

        applied.Applied.ShouldBeFalse();
        applied.Reason.ShouldContain("No plan");
    }

    [Fact]
    public void ShouldRefuseToApplyWithoutTheWriteFlag()
    {
        var (sessions, lease) = Open(mayWrite: false);
        var preview = lease.Changes.Rename("M:Fresh.Hello.Text~System.String", "Label");
        var before = File.ReadAllText(Path.Combine(lease.Root, "Hello.cs"));

        // A session of a directory that was declared read-only answers with the reason and writes
        // nothing: a client cannot talk its way into changing a file.
        var answer = new ChangeTools(new McpReplies(), sessions).Apply(preview.PlanId);
        answer.IsError.ShouldBe(false);

        // The refusal names the option that would allow the write, so a caller can tell the person
        // what to add to the command line instead of leaving them to guess.
        var reason = answer.StructuredContent!.Value.GetProperty("reason").GetString()!;
        reason.ShouldContain("--writable-root");
        reason.ShouldContain("--allow-writes");

        File.ReadAllText(Path.Combine(lease.Root, "Hello.cs")).ShouldBe(before);
    }

    [Fact]
    public void ShouldApplyThroughTheToolWhenTheFlagIsGiven()
    {
        var (sessions, lease) = Open(mayWrite: true);
        var preview = lease.Changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        var answer = new ChangeTools(new McpReplies(), sessions).Apply(preview.PlanId);

        answer.IsError.ShouldBe(false);
        File.ReadAllText(Path.Combine(lease.Root, "Hello.cs")).ShouldContain("public string Label()");
    }

    [Fact]
    public void ShouldPreviewARenameThroughTheTool()
    {
        var (sessions, _) = Open(mayWrite: false);

        var answer = new ChangeTools(new McpReplies(), sessions).Rename("M:Fresh.Hello.Text~System.String", "Label");

        // A preview needs no write flag: it reads the code and reports what a change would do.
        answer.IsError.ShouldBe(false);
        answer.StructuredContent!.Value.TryGetProperty("planId", out var plan).ShouldBeTrue();
        plan.GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void ShouldOfferAnUndoThatPutsTheCodeBack()
    {
        var (changes, root) = Loaded();
        var before = File.ReadAllText(Path.Combine(root, "Hello.cs"));
        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        var applied = changes.Apply(preview.PlanId);
        applied.UndoPlanId.ShouldNotBeNullOrEmpty();
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldContain("public string Label()");

        var undone = changes.Apply(applied.UndoPlanId);

        // The code is exactly what it was, byte for byte: an undo that left the file merely compilable
        // would not be the thing a person asked for.
        undone.Applied.ShouldBeTrue(undone.Reason);
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldBe(before);
    }

    [Fact]
    public void ShouldRefuseToUndoWhenTheFileChangedAfterTheWrite()
    {
        var (changes, root) = Loaded();
        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");
        var applied = changes.Apply(preview.PlanId);

        // A person edits the renamed file before asking for the undo. Erasing that edit would be worse
        // than leaving the rename in place, so the undo refuses and says why.
        File.AppendAllText(Path.Combine(root, "Hello.cs"), "\n// a note added after the write\n");
        var changed = File.ReadAllText(Path.Combine(root, "Hello.cs"));

        var undone = changes.Apply(applied.UndoPlanId);

        undone.Applied.ShouldBeFalse();
        undone.Reason.ShouldContain("changed after the plan");
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldBe(changed);
    }

    [Fact]
    public void ShouldNotApplyTheSameUndoTwice()
    {
        var (changes, _) = Loaded();
        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");
        var applied = changes.Apply(preview.PlanId);

        changes.Apply(applied.UndoPlanId).Applied.ShouldBeTrue();
        var again = changes.Apply(applied.UndoPlanId);

        // A plan is used once, the undo included: a second call would write the old text over a file
        // that already has it, or worse, over a file somebody edited in between.
        again.Applied.ShouldBeFalse();
        again.Reason.ShouldContain("No plan");
    }

    [Fact]
    public void ShouldOfferAnUndoOfAFormat()
    {
        var root = Directory("Fresh", "namespace Fresh\n{\n    public class Untidy   \n    {\n    }\n}\n\n\n");
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);
        var changes = new ChangeQuery(services, session, new SymbolQuery(services, session, new MapIndex(root, services)), new ChangePlans());
        var before = File.ReadAllText(Path.Combine(root, "Hello.cs"));

        var preview = changes.Format("Hello.cs");
        var applied = changes.Apply(preview.PlanId);
        applied.UndoPlanId.ShouldNotBeNullOrEmpty();
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldNotBe(before);

        changes.Apply(applied.UndoPlanId).Applied.ShouldBeTrue();

        // A format is undone as a whole file, trailing whitespace and the extra line breaks included.
        File.ReadAllText(Path.Combine(root, "Hello.cs")).ShouldBe(before);
    }

    [Fact]
    public void ShouldNotReportAStaleAnswerAfterAWrite()
    {
        var root = Directory("Fresh", Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);
        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        var changes = new ChangeQuery(services, session, symbols, new ChangePlans());

        var preview = changes.Rename("M:Fresh.Hello.Text~System.String", "Label");
        changes.Apply(preview.PlanId).Applied.ShouldBeTrue();

        // Before this, every answer after a write carried stale and asked for session_load. The session
        // now compiles the projects that hold the written file itself, so the next answer describes the
        // code as it is.
        var after = symbols.Get("M:Fresh.Hello.Label~System.String");
        after.Stale.ShouldBeFalse(after.Reason);
        after.Symbol.ShouldNotBeNull();
        after.Symbol!.Name.ShouldBe("Label");
    }

    [Fact]
    public void ShouldStampAnAnswerThatRefusesToWrite()
    {
        var (sessions, lease) = Open(mayWrite: false);
        var preview = lease.Changes.Rename("M:Fresh.Hello.Text~System.String", "Label");

        // A refusal is still an answer about this session: it carries the root and the generation of
        // every other answer, so a client can tell which session and which code it describes.
        var answer = new ChangeTools(new McpReplies(), sessions).Apply(preview.PlanId);
        var structured = answer.StructuredContent!.Value;

        structured.GetProperty("applied").GetBoolean().ShouldBeFalse();
        structured.GetProperty("root").GetString().ShouldNotBeNullOrEmpty();
        structured.GetProperty("generation").GetInt32().ShouldBeGreaterThan(0);
        structured.GetProperty("tier").GetString().ShouldBe(SessionTiers.Compilation);
    }

    /// <summary>
    /// A session of a directory, opened through the store the server uses, so a tool is driven exactly
    /// as a client drives it: by the name of a session and not by an object a test built itself.
    /// </summary>
    private (IWorkspaceSessions Sessions, SessionLease Lease) Open(bool mayWrite)
    {
        var root = Directory("Fresh", Source);
        var plan = new SessionPlan([new SessionRoot("fresh", root, mayWrite)], SessionPlan.DefaultMaxSessions);
        var sessions = new WorkspaceSessions(
            plan,
            new TestServices(),
            new ProjectQuery(new MsBuild()),
            new ResponseBudget(ResponseBudget.Default),
            new RecordingStdErr());

        var lease = sessions.Get(null);
        lease.Session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);
        return (sessions, lease);
    }

    private (IChangeQuery Changes, string Root) Loaded()
    {
        var root = Directory("Fresh", Source);
        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (new ChangeQuery(services, session, symbols, new ChangePlans()), root);
    }

    private string Directory(string name, string source)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-change-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        _roots.Add(root);

        File.WriteAllText(
            Path.Combine(root, name + ".csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n"
            + "  <PropertyGroup>\n"
            + "    <TargetFramework>net11.0</TargetFramework>\n"
            + "    <Nullable>enable</Nullable>\n"
            + "    <ImplicitUsings>disable</ImplicitUsings>\n"
            + "  </PropertyGroup>\n"
            + "</Project>\n");
        File.WriteAllText(Path.Combine(root, "Hello.cs"), source);
        return root;
    }

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            try
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // The compiler may still hold a file on Windows; a leftover directory is harmless.
            }
        }

        _roots.Clear();
    }

    /// <summary>The answer of a build that could not compile, so a session falls back to the map.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new() { ProjectPath = projectPath, Error = "no build" };
    }
}
