namespace AI.Assist.Build.Core.Targets;

/// <summary>Builds the whole solution in the requested configuration.</summary>
class BuildTarget(Settings settings, Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "build", "Build the solution", "b");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var result = runner.Run(
            "dotnet",
            new[] { "build", "AI.Assist.slnx", "-c", settings.Configuration, "-v", "minimal", "--nologo" },
            env.GetPath(PathType.SolutionDirectory));

        result.EnsureSuccess("build");
        Console.WriteLine(result.Output.Trim());
        return Task.FromResult(result.ExitCode);
    }
}

/// <summary>Runs the tests of the solution.</summary>
class TestTarget(Settings settings, Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "test", "Run the tests", "t");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var result = runner.Run(
            "dotnet",
            new[] { "test", "AI.Assist.slnx", "-c", settings.Configuration, "--no-build", "-v", "minimal", "--nologo" },
            env.GetPath(PathType.SolutionDirectory));

        result.EnsureSuccess("test");
        Console.WriteLine(result.Output.Trim());
        return Task.FromResult(result.ExitCode);
    }
}

/// <summary>Builds the NuGet packages of the tool and its libraries.</summary>
class PackTarget(Settings settings, Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "pack", "Create NuGet packages", "p");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);
        var packages = env.GetPath(PathType.PackagesDirectory);
        Directory.CreateDirectory(packages);

        var result = runner.Run(
            "dotnet",
            new[]
            {
                "pack", "src/AI.Assist/AI.Assist.csproj", "src/AI.Assist.Cli/AI.Assist.Cli.csproj",
                "-c", settings.Configuration, "-o", packages, "--nologo"
            },
            root);

        result.EnsureSuccess("pack");
        Console.WriteLine(result.Output.Trim());
        return Task.FromResult(result.ExitCode);
    }
}

/// <summary>Installs the tool from the local packages, so the repository can be used as a consumer.</summary>
class ToolTarget(Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        commands.RegisterAsync(this, "tool", "Install the local tool package", "i");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);
        var packages = env.GetPath(PathType.PackagesDirectory);
        var result = runner.Run(
            "dotnet",
            new[] { "tool", "update", "ai-assist", "--tool-path", Path.Combine(root, ".tools"), "--add-source", packages, "--prerelease" },
            root);

        Console.WriteLine(result.ExitCode == 0 ? result.Output.Trim() : result.Error.Trim());
        return Task.FromResult(result.ExitCode);
    }
}
