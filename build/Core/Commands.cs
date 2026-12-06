namespace AI.Assist.Build.Core;

/// <summary>Registers a target as a command of the build.</summary>
class Commands(RootCommand rootCommand)
{
    public Task RegisterAsync<T>(ITarget<T> target, string name, string description, params string[] aliases)
    {
        var command = new Command(name, description);
        command.SetAction(async _ =>
        {
            Console.WriteLine("\"" + description + "\" started");
            var result = await target.RunAsync(CancellationToken.None);
            Console.WriteLine("\"" + description + "\" finished with result " + result);
        });

        foreach (var alias in aliases)
        {
            command.Aliases.Add(alias);
        }

        rootCommand.Subcommands.Add(command);
        return Task.CompletedTask;
    }
}
