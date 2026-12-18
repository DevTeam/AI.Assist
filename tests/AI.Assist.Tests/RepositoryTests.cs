using System;
using System.Diagnostics;
using System.IO;
using AI.Assist.Abstractions;
using AI.Assist.Cli;
using AI.Assist.Core;

namespace AI.Assist.Tests;

/// <summary>
/// Finds the repository of a directory and names its revision. The search is checked against a real Git
/// repository, because the defect it covers is a property of Git and not of a stub: a linked worktree
/// keeps <c>.git</c> as a file that names the directory of the main checkout.
/// </summary>
public sealed class RepositoryTests : IDisposable
{
    private readonly TempRepo _repo = new TempRepo();
    private readonly RepositoryLocator _locator = new RepositoryLocator(new Composition().Services);
    private readonly string _worktree;

    public RepositoryTests()
    {
        var repository = InitRepository();
        _worktree = AddWorktree(repository);
        Directory.CreateDirectory(Path.Combine(_worktree, "src"));
    }

    /// <summary>
    /// A caller names a directory of the repository, so the search has to treat <c>.git</c> as a marker
    /// whether it is a directory or a file. A worktree was not recognised at all.
    /// </summary>
    [Fact]
    public void ShouldFindTheRootOfALinkedWorktree()
    {
        Canonical(_locator.FindRoot(Path.Combine(_worktree, "src"))).ShouldBe(Canonical(_worktree));
    }

    /// <summary>
    /// <c>revision</c> is the fact that makes <c>verify</c> useful: it says which commit the snapshot
    /// describes. A worktree that reported <c>nogit</c> made every snapshot of it look stale, and the
    /// tool then had no way to prove that a map matches the sources it was built from.
    /// </summary>
    [Fact]
    public void ShouldNameTheRevisionOfALinkedWorktree()
    {
        var revision = _locator.Revision(Canonical(_worktree));

        revision.ShouldNotBe("nogit");
        revision.Length.ShouldBe(40);
    }

    [Fact]
    public void ShouldReportNoGitForADirectoryWithoutARepository()
    {
        var plain = Path.Combine(_repo.Root, "plain");
        Directory.CreateDirectory(plain);

        _locator.Revision(Canonical(plain)).ShouldBe("nogit");
    }

    /// <summary>
    /// A command receives the directory it was started in, and an editor may name one that a build has
    /// already removed. Failing with an exception instead of walking to the nearest directory that
    /// exists makes the tool unusable from such a shell.
    /// </summary>
    [Fact]
    public void ShouldNotFailOnADirectoryThatDoesNotExist()
    {
        var missing = Path.Combine(_worktree, "src", "removed");

        Canonical(_locator.FindRoot(missing)).ShouldBe(Canonical(_worktree));
    }

    public void Dispose()
    {
        // Git keeps the administrative files of a worktree in the main repository and marks its objects
        // read-only, so it removes the worktree itself; otherwise the delete of the temporary directory
        // fails on an object file it may not touch.
        Git(Path.Combine(_repo.Root, "main"), "worktree", "remove", "--force", _worktree);
        ClearReadOnly(_repo.Root);
        _repo.Dispose();
    }

    /// <summary>Lets the temporary directory be removed even when Git marked a file read-only.</summary>
    private static void ClearReadOnly(string directory)
    {
        foreach (var path in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }
    }

    /// <summary>A repository with one commit, so a worktree of it can be added.</summary>
    private string InitRepository()
    {
        var root = Path.Combine(_repo.Root, "main");
        Directory.CreateDirectory(root);
        Git(root, "init", "--quiet", "--initial-branch=main");
        _repo.Write("main/readme.txt", "one line\n");
        Git(root, "add", "readme.txt");
        Git(root, "commit", "--quiet", "-m", "first");
        return root;
    }

    private string AddWorktree(string repository)
    {
        var worktree = Path.Combine(_repo.Root, "linked");
        Git(repository, "worktree", "add", "--quiet", worktree, "--detach");
        return worktree;
    }

    private static void Git(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // A test machine has no identity for a commit and must not be asked for one.
        foreach (var argument in new[] { "-c", "user.name=AI.Assist", "-c", "user.email=ai-assist@example.com", "-c", "commit.gpgsign=false" })
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo);
        var output = process!.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(30000).ShouldBeTrue();
        process.ExitCode.ShouldBe(0, "git " + string.Join(" ", arguments) + " failed: " + error + output);
    }

    private static string Canonical(string path) =>
        new MapPaths().Canonicalize(path);
}
