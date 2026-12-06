using System;
using System.Globalization;
using System.IO;
using AI.Assist.Abstractions;

namespace AI.Assist.Cli;

/// <summary>
/// Parses the command line by hand: five commands with one optional root and one flag each do not
/// need a dependency, and a tool that ships into a build has to start in a few milliseconds.
/// </summary>
public static class Program
{
    private const string Usage =
        "Usage: dotnet ai-assist <command> [--root <directory>] [--budget <characters>] [--dry-run] [--verbose]\n" +
        "Commands:\n" +
        "  init      install the agent guidance (AGENTS.md block, code-map skill) into a repository\n" +
        "  remove    remove the files this tool installed, keeping the ones you edited\n" +
        "  status    show the work directories and whether the snapshot is fresh\n" +
        "  publish   build .ai/ from the obj/ai/ of the last build\n" +
        "  verify    exit with 1 when .ai/ does not match the current sources\n" +
        "  watch     keep obj/ai/ current while you edit, without a full build (Ctrl+C to stop)";

    public static int Main(string[] args)
    {
        var output = Console.Out;
        var error = Console.Error;
        var commands = new Commands(output, error);
        if (args.Length == 0)
        {
            output.WriteLine(Usage);
            return 2;
        }

        var command = args[0];
        if (command is "-h" or "--help" or "help")
        {
            output.WriteLine(Usage);
            return 0;
        }

        string? root = null;
        var budget = MapSchema.MapBudget;
        var dryRun = false;
        var verbose = false;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--root":
                    if (i + 1 >= args.Length)
                    {
                        error.WriteLine("--root needs a directory.");
                        return 2;
                    }

                    root = args[++i];
                    break;
                case "--budget":
                    if (i + 1 >= args.Length || !int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out budget) || budget < 1000)
                    {
                        error.WriteLine("--budget needs a number of at least 1000.");
                        return 2;
                    }

                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--verbose":
                    verbose = true;
                    break;
                default:
                    error.WriteLine("Unknown option: " + args[i]);
                    error.WriteLine(Usage);
                    return 2;
            }
        }

        var start = root == null ? Directory.GetCurrentDirectory() : Path.GetFullPath(root);
        if (!Directory.Exists(start))
        {
            error.WriteLine("No such directory: " + start);
            return 2;
        }

        var repositoryRoot = Repository.FindRoot(start);
        var version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        switch (command)
        {
            case "init":
                return commands.Init(repositoryRoot, dryRun);
            case "remove":
                return commands.Remove(repositoryRoot, dryRun);
            case "status":
                return commands.Status(repositoryRoot);
            case "publish":
                return commands.Publish(repositoryRoot, budget, version);
            case "verify":
                return commands.Verify(repositoryRoot);
            case "watch":
                return new Watcher(repositoryRoot, output, error).Run(verbose);
            default:
                error.WriteLine("Unknown command: " + command);
                error.WriteLine(Usage);
                return 2;
        }
    }
}
