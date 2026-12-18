using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The sessions of one server: which directories it serves, what a call without a session gets, and what
/// happens when more directories are asked about than the server keeps open at once.
/// </summary>
/// <remarks>
/// The store is driven without a process: a session of a directory costs a compilation, and the rules
/// these tests assert — the name of a session, the refusal of a name it does not serve, the order of
/// eviction — are decisions of the store and not of the protocol.
/// </remarks>
public class WorkspaceSessionsTests : IDisposable
{
    private readonly List<string> _directories = new();

    [Fact]
    public void ShouldServeTheOnlyDirectoryWithoutASessionName()
    {
        var root = Directory("Alpha");
        var sessions = Store(new SessionRoot("alpha", root, mayWrite: false));

        var described = sessions.Describe();

        // One directory is the case every client that predates sessions is in: a call that names none
        // works, and the answer says which session it was.
        described.DefaultSession.ShouldBe("alpha");
        described.Sessions.Length.ShouldBe(1);
        described.Sessions[0].Root.ShouldBe(root);
        described.Sessions[0].Open.ShouldBeFalse();
        sessions.Get(null).Root.ShouldBe(root);
        sessions.Describe().Sessions[0].Open.ShouldBeTrue();
    }

    [Fact]
    public void ShouldRefuseACallThatNamesNoSessionWhenSeveralAreServed()
    {
        var alpha = Directory("Alpha");
        var beta = Directory("Beta");
        var sessions = Store(new SessionRoot("alpha", alpha, true), new SessionRoot("beta", beta, false));

        var refusal = Should.Throw<InvalidOperationException>(() => sessions.Get(null));

        // A guess here would answer about the wrong repository, so the refusal names every session the
        // server can serve and the client corrects its next call.
        refusal.Message.ShouldContain("alpha");
        refusal.Message.ShouldContain("beta");
        sessions.Describe().DefaultSession.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRefuseASessionThatWasNotDeclared()
    {
        var alpha = Directory("Alpha");
        var sessions = Store(new SessionRoot("alpha", alpha, false));

        var refusal = Should.Throw<InvalidOperationException>(() => sessions.Get("nowhere"));

        // A session is never opened on a directory a request names: the right to read and write it is a
        // decision of the person who started the server.
        refusal.Message.ShouldContain("alpha");
        refusal.Message.ShouldContain("No session 'nowhere'");
    }

    [Fact]
    public void ShouldKeepTheRightOfEachDirectory()
    {
        var alpha = Directory("Alpha");
        var beta = Directory("Beta");
        var sessions = Store(new SessionRoot("alpha", alpha, true), new SessionRoot("beta", beta, false));

        sessions.Get("alpha").MayWrite.ShouldBeTrue();
        sessions.Get("beta").MayWrite.ShouldBeFalse();
    }

    [Fact]
    public void ShouldDropTheLeastRecentlyUsedSessionAboveTheCap()
    {
        var alpha = Directory("Alpha");
        var beta = Directory("Beta");
        var gamma = Directory("Gamma");
        var stderr = new RecordingStdErr();
        var sessions = Store(
            stderr,
            2,
            new SessionRoot("alpha", alpha, false),
            new SessionRoot("beta", beta, false),
            new SessionRoot("gamma", gamma, false));

        sessions.Get("alpha");
        sessions.Get("beta");

        // The use of alpha is repeated, so beta is the one that was idle longest and the one the cap
        // costs the caller; opening gamma drops it and keeps the two that were used most recently.
        sessions.Get("alpha");
        sessions.Get("gamma");

        var described = sessions.Describe();
        described.Sessions.Single(entry => entry.Id == "alpha").Open.ShouldBeTrue();
        described.Sessions.Single(entry => entry.Id == "beta").Open.ShouldBeFalse();
        described.Sessions.Single(entry => entry.Id == "gamma").Open.ShouldBeTrue();
        stderr.Lines.ShouldContain(line => line.Contains("dropped the session beta"));
    }

    [Fact]
    public void ShouldKeepTheSameSessionForRepeatedCalls()
    {
        var alpha = Directory("Alpha");
        var sessions = Store(new SessionRoot("alpha", alpha, true));

        var first = sessions.Get(null);
        var second = sessions.Get(null);

        // A session is opened once: a caller that asks two questions about one directory pays for the
        // compilation once, and every answer describes the same code.
        second.ShouldBeSameAs(first);
    }

    [Fact]
    public void ShouldNameTheDirectoryAndNotOnlyThePath()
    {
        var alpha = Directory("Alpha");
        var beta = Directory("Beta");
        var sessions = Store(new SessionRoot("alpha", alpha, false), new SessionRoot("beta", beta, false));

        // A client may pass the path it read in an answer; a session is found by either name.
        sessions.Get(alpha).Id.ShouldBe("alpha");
        sessions.Get(beta).Id.ShouldBe("beta");
    }

    [Fact]
    public void ShouldGiveEachSessionItsOwnPlansOfChanges()
    {
        var alpha = Directory("Alpha");
        var beta = Directory("Beta");
        var sessions = Store(new SessionRoot("alpha", alpha, true), new SessionRoot("beta", beta, true));

        // The plans of a change belong to one directory: a plan made from the code of one session must
        // not be applied by the tool of another, even when one command started both.
        sessions.Get("alpha").Plans.ShouldBe(0);
        sessions.Get("beta").Plans.ShouldBe(0);
        sessions.Get("alpha").ShouldNotBeSameAs(sessions.Get("beta"));
    }

    private WorkspaceSessions Store(params SessionRoot[] roots) => Store(new RecordingStdErr(), SessionPlan.DefaultMaxSessions, roots);

    private WorkspaceSessions Store(RecordingStdErr stderr, int maxSessions, params SessionRoot[] roots) =>
        new(
            new SessionPlan(roots, maxSessions),
            new TestServices(),
            new ProjectQuery(new MsBuild()),
            new ResponseBudget(ResponseBudget.Default),
            stderr);

    private string Directory(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-sessions-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, name + ".csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        _directories.Add(root);
        return root;
    }

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            try
            {
                System.IO.Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // A session may still hold a file on Windows; a leftover directory is harmless.
            }
        }

        _directories.Clear();
    }
}
