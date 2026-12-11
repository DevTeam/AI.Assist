using System;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>The factory of a watcher for one repository, created by the composition of the tool.</summary>
public interface IWatcherFactory
{
    IWatcher Create(string root);
}

/// <summary>Creates a watcher of the console, which is the only place a watcher writes to.</summary>
public sealed class WatcherFactory : IWatcherFactory
{
    private readonly IServices _services;
    private readonly IConsole _console;

    public WatcherFactory(IServices services, IConsole console)
    {
        _services = services;
        _console = console;
    }

    public IWatcher Create(string root) => new Watcher(root, _services.Paths, _console);
}
