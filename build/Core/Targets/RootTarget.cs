namespace AI.Assist.Build.Core.Targets;

/// <summary>
/// Entry point of the build: registers every target while the composition is created, then runs the
/// command that the arguments name. The targets come as constructor parameters, not as a collection of
/// one interface, so the composition has exactly one binding of each concrete type.
/// </summary>
class RootTarget(
    RootCommand rootCommand,
    Settings settings,
    BuildTarget build,
    TestTarget test,
    PackTarget pack,
    BundleTarget bundle,
    ToolTarget tool,
    SampleTarget sample,
    IndexTarget index,
    VerifyTarget verify,
    ReadmeTarget readme,
    WatchTarget watch)
    : ITarget<int>
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        // The order decides the order of the commands in the help text; a command of its own keeps
        // that order in the README it generates.
        foreach (var target in new IInitializable[] { build, test, pack, bundle, tool, sample, index, verify, readme, watch })
        {
            await target.InitializeAsync(cancellationToken);
        }

        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var parseResult = rootCommand.Parse(args);
        if (parseResult.Errors.Count > 0)
        {
            foreach (var error in parseResult.Errors)
            {
                Console.Error.WriteLine(error.Message);
            }

            return 1;
        }

        Console.WriteLine("Configuration: " + settings.Configuration);
        Console.WriteLine("Tests: " + settings.Tests);
        return await parseResult.InvokeAsync(cancellationToken: cancellationToken);
    }
}
