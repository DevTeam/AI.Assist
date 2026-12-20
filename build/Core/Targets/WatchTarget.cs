namespace AI.Assist.Build.Core.Targets;

/// <summary>
/// Keeps the map current while a person edits code, using the same design-time compilation an IDE
/// performs. A full build already writes the map; this is for an editor that compiles only on demand.
/// </summary>
class WatchTarget(Commands commands, Settings settings, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "watch", "Keep obj/ai current while you edit", "w");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);
        return runner.RunInteractive(
            "dotnet",
            new[]
            {
                "run", "--project", "src/AI.Assist.Cli/AI.Assist.Cli.csproj", "-c", "Debug", "-f", settings.ToolFramework, "--",
                "watch", "--root", root
            },
            root);
    }
}
