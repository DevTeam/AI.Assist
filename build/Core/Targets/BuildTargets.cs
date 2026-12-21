namespace AI.Assist.Build.Core.Targets;

/// <summary>Builds the whole solution in the requested configuration.</summary>
class BuildTarget(Settings settings, Commands commands, Env env, ProcessRunner runner)
    : IInitializable, ITarget<int>
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        // Not "build": the root command of this build tool is called build as well, and a command
        // cannot carry the name of its own root.
        commands.RegisterAsync(this, "compile", "Build the solution", "b");

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "build", "AI.Assist.slnx", "-c", settings.Configuration, "-v", "minimal", "--nologo"
        };
        arguments.AddRange(settings.VersionProperties());

        var result = runner.Run(
            "dotnet",
            arguments,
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

    // A consumer installs two packages: the targets and the tool. The libraries next to them are the
    // implementation of both and travel inside them, so they are never packed on their own.
    //
    // The exception is the format: AI.Assist.Abstractions is a published contract, because a generator
    // outside this repository writes facts in it. It keeps a version of its own and is installed as a
    // library, so it is packed together with the two packages above.
    private readonly string[] _packages =
    {
        "src/AI.Assist/AI.Assist.csproj",
        "src/AI.Assist.Cli/AI.Assist.Cli.csproj",
        "src/AI.Assist.Abstractions/AI.Assist.Abstractions.csproj",
        "src/AI.Assist.Common/AI.Assist.Common.csproj"
    };

    public Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = env.GetPath(PathType.SolutionDirectory);
        var packages = env.GetPath(PathType.PackagesDirectory);
        Directory.CreateDirectory(packages);

        // One project per call: dotnet pack accepts a single project at a time.
        foreach (var project in _packages)
        {
            var arguments = new List<string>
            {
                "pack", project, "-c", settings.Configuration, "-o", packages, "--nologo"
            };
            arguments.AddRange(settings.VersionProperties());

            var result = runner.Run("dotnet", arguments, root);
            result.EnsureSuccess("pack of " + project);
            Console.WriteLine(result.Output.Trim());
        }

        return Task.FromResult(0);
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
            new[] { "tool", "update", "AI.Assist.Cli", "--tool-path", Path.Combine(root, ".tools"), "--add-source", packages, "--prerelease" },
            root);

        Console.WriteLine(result.ExitCode == 0 ? result.Output.Trim() : result.Error.Trim());
        return Task.FromResult(result.ExitCode);
    }
}
