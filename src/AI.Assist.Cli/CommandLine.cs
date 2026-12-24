using System;
using AI.Assist.Abstractions;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>
/// Parses the command line by hand: five commands with one optional root and one flag each do not need
/// a dependency, and a tool that ships into a build has to start in a few milliseconds. The parser is a
/// service like any other, so the composition of the tool has one entry point and the main method holds
/// no logic of its own.
/// </summary>
public interface ICommandLine
{
    /// <summary>Runs the command of the arguments and returns the process exit code.</summary>
    int Run(string[] args);
}

/// <summary>The command line of <c>ai-assist</c>.</summary>
public sealed class CommandLine : ICommandLine
{
    private const string Usage =
        "Usage: dotnet ai-assist <command> [--root <directory>] [--budget <characters>] [--dry-run] [--verbose]\n" +
        "       dotnet ai-assist mcp [--root <directory>]... [--writable-root <directory>]... [--max-sessions <count>]\n" +
        "                         [--no-map-fallback]\n" +
        "Commands:\n" +
        "  init      install the agent guidance and the code-map skill into a repository\n" +
        "  remove    remove the files this tool installed, keeping the ones you edited\n" +
        "  status    show the work directories and whether the snapshot is fresh\n" +
        "  publish   build .ai/ from the obj/ai/ of the last build\n" +
        "  verify    exit with 1 when .ai/ does not match the current sources\n" +
        "  watch     keep obj/ai/ current while you edit, without a full build\n" +
        "  mcp       serve the declared directories to an MCP client over stdin and stdout\n" +
        "Options:\n" +
        "  --root           for mcp, a directory to serve read-only; repeat it to serve several\n" +
        "  --writable-root  for mcp, a directory a tool may change; repeat it to serve several\n" +
        "  --allow-writes   make the single --root writable; the same as naming it with --writable-root\n" +
        "  --max-sessions   for mcp, how many sessions stay open at once (least recently used first)\n" +
        "  --no-map-fallback for mcp, refuse a question the loaded compilations cannot answer instead of\n" +
        "                    answering it from the map of the last build\n" +
        "  --budget         the upper bound of MAP.md and of one answer of mcp in characters (at least 1000)";

    private readonly ICommands _commands;
    private readonly IRepositoryLocator _repository;
    private readonly IServices _services;
    private readonly IWatcherFactory _watchers;
    private readonly IMcpServers _mcp;
    private readonly IConsole _console;

    public CommandLine(
        ICommands commands,
        IRepositoryLocator repository,
        IServices services,
        IWatcherFactory watchers,
        IMcpServers mcp,
        IConsole console)
    {
        _commands = commands;
        _repository = repository;
        _services = services;
        _watchers = watchers;
        _mcp = mcp;
        _console = console;
    }

    public int Run(string[] args)
    {
        if (args.Length == 0)
        {
            _console.WriteLine(Usage);
            return 2;
        }

        var command = args[0];
        if (command is "-h" or "--help" or "help")
        {
            _console.WriteLine(Usage);
            return 0;
        }

        string? root = null;
        var roots = new System.Collections.Generic.List<(string Directory, bool MayWrite)>();
        var budget = IMapSchema.MapBudget;
        var budgetGiven = false;
        var dryRun = false;
        var verbose = false;
        var allowWrites = false;
        var maxSessions = Mcp.SessionPlan.DefaultMaxSessions;
        var mapFallback = true;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--root":
                    if (i + 1 >= args.Length)
                    {
                        _console.WriteError("--root needs a directory.");
                        return 2;
                    }

                    root = args[++i];
                    roots.Add((root, false));
                    break;
                case "--writable-root":
                    if (i + 1 >= args.Length)
                    {
                        _console.WriteError("--writable-root needs a directory.");
                        return 2;
                    }

                    root = args[++i];
                    roots.Add((root, true));
                    break;
                case "--max-sessions":
                    if (i + 1 >= args.Length
                        || !int.TryParse(args[++i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out maxSessions)
                        || maxSessions < 1)
                    {
                        _console.WriteError("--max-sessions needs a number of at least 1.");
                        return 2;
                    }

                    break;
                case "--no-map-fallback":
                    mapFallback = false;
                    break;
                case "--budget":
                    if (i + 1 >= args.Length
                        || !int.TryParse(args[++i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out budget)
                        || budget < 1000)
                    {
                        _console.WriteError("--budget needs a number of at least 1000.");
                        return 2;
                    }

                    budgetGiven = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--verbose":
                    verbose = true;
                    break;
                case "--allow-writes":
                    allowWrites = true;
                    break;
                default:
                    _console.WriteError("Unknown option: " + args[i]);
                    _console.WriteLine(Usage);
                    return 2;
            }
        }

        // MCP validates each root independently. Checking the last --root here would reject the entire set.
        if (command == "mcp")
        {
            return Serve(roots, allowWrites, maxSessions, budgetGiven ? budget : Mcp.ResponseBudget.Default, mapFallback);
        }

        var start = root == null ? _services.Paths.Canonicalize(Environment.CurrentDirectory) : _services.Paths.Canonicalize(root);
        if (!System.IO.Directory.Exists(start))
        {
            _console.WriteError("No such directory: " + start);
            return 2;
        }

        var repositoryRoot = _repository.FindRoot(start);
        var version = typeof(CommandLine).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        switch (command)
        {
            case "init":
                return _commands.Init(repositoryRoot, dryRun);
            case "remove":
                return _commands.Remove(repositoryRoot, dryRun);
            case "status":
                return _commands.Status(repositoryRoot);
            case "publish":
                return _commands.Publish(repositoryRoot, budget, version);
            case "verify":
                return _commands.Verify(repositoryRoot);
            case "watch":
                return _watchers.Create(repositoryRoot).Run(verbose);
            default:
                _console.WriteError("Unknown command: " + command);
                _console.WriteLine(Usage);
                return 2;
        }
    }

    /// <summary>
    /// Serves the directories of the run. A command that names none serves the repository of the current
    /// directory, which is what every client that predates sessions gets; a command that names several
    /// serves each of them with the right it was given. <c>--allow-writes</c> keeps its old meaning for a
    /// single root and is refused beside several, because it does not say which of them it is about.
    /// </summary>
    private int Serve(
        System.Collections.Generic.List<(string Directory, bool MayWrite)> named,
        bool allowWrites,
        int maxSessions,
        int budget,
        bool mapFallback = true)
    {
        if (allowWrites && named.Count > 1)
        {
            // A flag beside several directories cannot name the one it is about; a caller that means one
            // of them writes --writable-root instead. Deciding for it would widen a right it did not give.
            _console.WriteError("--allow-writes names one directory; use --writable-root beside several.");
            return 2;
        }

        if (named.Count == 0)
        {
            // A client that names no directory gets the repository of the current one, resolved as every
            // other command resolves it, and the cap and the fallback it was started with: dropping them
            // here made --max-sessions and --no-map-fallback silently ineffective in the default case.
            var current = _repository.FindRoot(_services.Paths.Canonicalize(Environment.CurrentDirectory));
            return _mcp.Serve(Mcp.SessionPlan.Of([(current, allowWrites)], maxSessions, mapFallback), budget);
        }

        var resolved = new System.Collections.Generic.List<(string Root, bool MayWrite)>();
        foreach (var (directory, mayWrite) in named)
        {
            try
            {
                var canonical = _services.Paths.Canonicalize(directory);
                if (!System.IO.Directory.Exists(canonical))
                {
                    _console.WriteError("No such directory: " + canonical);
                    continue;
                }

                resolved.Add((_repository.FindRoot(canonical), mayWrite || allowWrites));
            }
            catch (Exception error) when (error is UnauthorizedAccessException or System.IO.IOException or ArgumentException)
            {
                _console.WriteError("Skipping inaccessible MCP root " + directory + ": " + error.Message);
            }
        }

        if (resolved.Count == 0)
        {
            return 2;
        }
        return _mcp.Serve(Mcp.SessionPlan.Of(resolved, maxSessions, mapFallback), budget);
    }
}
