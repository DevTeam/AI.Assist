using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AI.Assist.Mcp;

namespace AI.Assist.Tests;

/// <summary>
/// The cancellation of a request: a caller that stops waiting must stop the work, and not keep a
/// compilation or a build busy for an answer nobody reads.
/// </summary>
/// <remarks>
/// The token is checked at the operations that would otherwise run to the end, so a test can pass one
/// that is already cancelled and assert the exception. The same rule reaches the build of a project:
/// the wait on MSBuild is sliced, so a cancelled request kills the process instead of holding it for the
/// whole timeout.
/// </remarks>
public class CancellationTests : IDisposable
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
    public void ShouldStopASymbolQueryThatWasCancelled()
    {
        var (symbols, _) = Loaded();

        Should.Throw<OperationCanceledException>(() =>
            symbols.Find("Hello", 50, cancellationToken: new CancellationToken(canceled: true)));
        Should.Throw<OperationCanceledException>(() =>
            symbols.Diagnostics(null, 50, cancellationToken: new CancellationToken(canceled: true)));
        Should.Throw<OperationCanceledException>(() =>
            symbols.At("Hello.cs", 5, 30, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void ShouldStopASemanticQueryThatWasCancelled()
    {
        var (_, semantic) = Loaded();

        Should.Throw<OperationCanceledException>(() =>
            semantic.Resolve("Hello.cs", 5, 30, new CancellationToken(canceled: true)));
        Should.Throw<OperationCanceledException>(() =>
            semantic.Check("Hello.cs", null, new CancellationToken(canceled: true)));
        Should.Throw<OperationCanceledException>(() =>
            semantic.Usings("Hello.cs", new CancellationToken(canceled: true)));
        Should.Throw<OperationCanceledException>(() =>
            semantic.Members("T:Fresh.Hello", 50, cancellationToken: new CancellationToken(canceled: true)));
    }

    [Fact]
    public void ShouldAnswerTheSameASLiveRequestWhenTheTokenIsNotCancelled()
    {
        var (symbols, _) = Loaded();

        // A token that nobody cancelled must not change the answer: the parameter is a way to stop, not a
        // switch that makes the tool refuse work.
        var answer = symbols.Find("Hello", 50, cancellationToken: CancellationToken.None);

        answer.Symbols.Length.ShouldBeGreaterThan(0);
        answer.Tier.ShouldBe(SessionTiers.Compilation, answer.Reason);
    }

    private (ISymbolQuery Symbols, IRoslynQuery Semantic) Loaded()
    {
        var root = Path.Combine(Path.GetTempPath(), "ai-assist-cancel-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(root);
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

        var services = new TestServices();
        var session = new WorkspaceSession(root, services, new ProjectQuery(new MsBuild()));
        session.Load("Fresh", CancellationToken.None).Tier.ShouldBe(SessionTiers.Compilation);

        var symbols = new SymbolQuery(services, session, new MapIndex(root, services));
        return (symbols, new RoslynQuery(services, session, symbols));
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
}
