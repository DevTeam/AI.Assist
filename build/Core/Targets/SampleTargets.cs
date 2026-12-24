namespace AI.Assist.Build.Core.Targets;

/// <summary>
/// Builds the sample solution and checks that the task wrote a map for it. This is the contract of
/// the tool seen from a consumer: a plain <c>dotnet build</c> must be enough.
/// </summary>
class SampleTarget(Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "sample", "Build the sample solution and check its map", "s");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var sample = env.GetPath(PathType.SampleDirectory);
        var result = runner.Run(
            "dotnet",
            new[] { "build", "Sample.slnx", "-c", "Release", "-v", "minimal", "--nologo" },
            sample);

        result.EnsureSuccess("sample build");
        Console.WriteLine(result.Output.Trim());

        // The map of a project lands next to that project's obj, not in one shared directory:
        // AI_AssistWorkDirectory is $(BaseIntermediateOutputPath)ai\$(MSBuildProjectName).
        var mapDirectory = Path.Combine(sample, "Sample.Core", "obj", "ai");
        var symbols = Directory.Exists(mapDirectory)
            ? Directory.GetFiles(mapDirectory, "symbols.ndjson", SearchOption.AllDirectories).FirstOrDefault()
            : null;

        if (symbols is null)
        {
            Console.Error.WriteLine("The sample build did not write a map under " + mapDirectory);
            return Task.FromResult(1);
        }

        var lines = File.ReadAllLines(symbols).Length;
        Console.WriteLine("Sample map: " + lines + " declarations in " + symbols);
        return Task.FromResult(0);
    }
}

/// <summary>
/// Checks that the snapshot in <c>.ai/</c> matches the sources, without writing it: the same two builds
/// <c>index</c> performs, then <c>ai-assist verify</c>, whose exit code is the answer of the step.
/// </summary>
class VerifyTarget(Commands commands, Settings settings, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "verify", "Verify that the .ai/ snapshot matches the sources");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);

        // The same two builds as `index`: the first produces the binaries, the second turns the map
        // on for the projects of the solution. Nothing here publishes, so a stale `.ai/` stays stale
        // and the verify below has something to report.
        var build = runner.Run(
            "dotnet",
            new[] { "build", "AI.Assist.slnx", "-c", "Release", "-v", "quiet", "--nologo", "-nr:false" },
            root);

        build.EnsureSuccess("build");

        var map = runner.Run(
            "dotnet",
            new[] { "build", "AI.Assist.slnx", "-c", "Release", "-v", "quiet", "--nologo", "-nr:false", "-p:_AI_AssistSelfMap=true" },
            root);

        map.EnsureSuccess("map of the repository");

        var verify = runner.Run(
            "dotnet",
            new[] { "run", "--project", "src/AI.Assist.Cli/AI.Assist.Cli.csproj", "-c", "Release", "--no-build", "-f", settings.ToolFramework, "--", "verify", "--root", root },
            root);

        // A stale or missing snapshot is exit code 1 of the tool: that is the answer of the step, not
        // a failure of the process, so it is printed and passed on as is.
        if (verify.ExitCode != 0 && verify.ExitCode != 1)
        {
            verify.EnsureSuccess("verify");
        }

        if (!string.IsNullOrWhiteSpace(verify.Output))
        {
            Console.WriteLine(verify.Output.Trim());
        }

        if (!string.IsNullOrWhiteSpace(verify.Error))
        {
            Console.Error.WriteLine(verify.Error.Trim());
        }

        return Task.FromResult(verify.ExitCode);
    }
}

/// <summary>Indexes the repository itself, so the map of the tool can be read by an agent.</summary>
class IndexTarget(Commands commands, Settings settings, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "index", "Write the map of this repository", "x");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);

        // Two builds, and node reuse is off in both. The first build produces the binaries, the task
        // assembly included. The second one is incremental and turns the map on for the projects of the
        // solution with the private opt-in property of the root Directory.Build.targets: it does nothing
        // but write obj/ai/ of each project, so it costs a hash per unchanged project and never
        // recompiles the task the running MSBuild has loaded. A reused MSBuild node would hold the task
        // assembly loaded after the step ends, and the next `compile` could not overwrite it.
        var build = runner.Run(
            "dotnet",
            new[] { "build", "AI.Assist.slnx", "-c", "Release", "-v", "quiet", "--nologo", "-nr:false" },
            root);

        build.EnsureSuccess("build");

        var map = runner.Run(
            "dotnet",
            new[] { "build", "AI.Assist.slnx", "-c", "Release", "-v", "quiet", "--nologo", "-nr:false", "-p:_AI_AssistSelfMap=true" },
            root);

        map.EnsureSuccess("map of the repository");

        var publish = runner.Run(
            "dotnet",
            new[] { "run", "--project", "src/AI.Assist.Cli/AI.Assist.Cli.csproj", "-c", "Release", "--no-build", "-f", settings.ToolFramework, "--", "publish", "--root", root },
            root);

        publish.EnsureSuccess("publish");
        Console.WriteLine(publish.Output.Trim());
        return Task.FromResult(0);
    }
}
