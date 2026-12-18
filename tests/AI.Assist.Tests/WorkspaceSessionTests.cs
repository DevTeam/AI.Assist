using System.Collections.Generic;
using System.IO;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The behaviour of a session that is handed a build answer instead of asking for one: what a load
/// reports for a project it cannot compile, and what it keeps when a load fails. The query itself is
/// covered by a test that drives the real SDK, because a fake cannot say whether MSBuild answers.
/// </summary>
public class WorkspaceSessionTests
{
    private readonly TestServices _services = new();

    [Fact]
    public void ShouldKeepServingWhenAProjectCannotBeCompiled()
    {
        using var directory = new ProjectDirectory("Broken");
        var session = new WorkspaceSession(directory.Root, _services, new FailingQuery("the SDK refused the project"));

        var result = session.Load("Broken", CancellationToken.None);

        // A failed load is an answer, not an exception: the session says what happened and what level
        // it reached, and a caller can act on both.
        result.Tier.ShouldBe(SessionTiers.Map);
        result.Reason.ShouldBe("the SDK refused the project");
        result.Projects.Count.ShouldBe(1);
        result.Projects[0].Loaded.ShouldBeFalse();
        result.Projects[0].Error.ShouldBe("the SDK refused the project");

        // The session is still alive: the project is known and answering about the rest goes on.
        session.Projects.Count.ShouldBe(1);
        session.Find("Broken").ShouldBeNull();
    }

    [Fact]
    public void ShouldSayWhyAProjectIsNotKnown()
    {
        using var directory = new ProjectDirectory("Known");
        var session = new WorkspaceSession(directory.Root, _services, new FailingQuery("unused"));

        var result = session.Load("Absent", CancellationToken.None);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Projects.Count.ShouldBe(0);
        result.Reason.ShouldContain("Absent");
    }

    [Fact]
    public void ShouldReportThatTheDirectoryHasNoProject()
    {
        using var directory = new ProjectDirectory(null);
        var session = new WorkspaceSession(directory.Root, _services, new FailingQuery("unused"));

        var result = session.Load(null, CancellationToken.None);

        result.Tier.ShouldBe(SessionTiers.Map);
        result.Projects.Count.ShouldBe(0);
        result.Reason.ShouldNotBeNullOrEmpty();
    }

    /// <summary>The answer of a build that could not compile the project.</summary>
    private sealed class FailingQuery : IProjectQuery
    {
        private readonly string _reason;

        public FailingQuery(string reason)
        {
            _reason = reason;
        }

        public ProjectQueryResult Query(string projectPath, CancellationToken cancellationToken) =>
            new ProjectQueryResult { ProjectPath = projectPath, Error = _reason };
    }

    /// <summary>
    /// A directory with one project file, or with none. The file is never built: the query of the test
    /// answers for it, so the directory only has to look like a repository to the session.
    /// </summary>
    private sealed class ProjectDirectory : System.IDisposable
    {
        public ProjectDirectory(string? name)
        {
            Root = Path.Combine(Path.GetTempPath(), "ai-assist-session-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            if (name != null)
            {
                File.WriteAllText(
                    Path.Combine(Root, name + ".csproj"),
                    "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
            }
        }

        public string Root { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A leftover directory of a test is not worth failing a run over.
            }
        }
    }
}
