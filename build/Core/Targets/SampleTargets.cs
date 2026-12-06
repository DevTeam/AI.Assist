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

        var workDirectory = Path.Combine(sample, "obj", "ai", "Sample.Core");
        var symbols = Path.Combine(workDirectory, "symbols.ndjson");
        if (!File.Exists(symbols))
        {
            Console.Error.WriteLine("The sample build did not write " + symbols);
            return Task.FromResult(1);
        }

        var lines = File.ReadAllLines(symbols).Length;
        Console.WriteLine("Sample map: " + lines + " declarations in " + symbols);
        return Task.FromResult(0);
    }
}

/// <summary>Indexes the repository itself, so the map of the tool can be read by an agent.</summary>
class IndexTarget(Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "index", "Write the map of this repository", "x");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);
        var build = runner.Run(
            "dotnet",
            new[] { "build", "AI.Assist.slnx", "-c", "Release", "-v", "quiet", "--nologo" },
            root);

        build.EnsureSuccess("build");

        var publish = runner.Run(
            "dotnet",
            new[] { "run", "--project", "src/AI.Assist.Cli/AI.Assist.Cli.csproj", "-c", "Release", "--no-build", "--", "publish", "--root", root },
            root);

        publish.EnsureSuccess("publish");
        Console.WriteLine(publish.Output.Trim());
        return Task.FromResult(0);
    }
}
