using System;

namespace AI.Assist.Cli;

/// <summary>
/// Where a command writes. An interface rather than two <see cref="System.IO.TextWriter"/> values,
/// because two writers of one type cannot be told apart by a composed graph, and a test wants to read
/// what a command said without redirecting the console of the whole process.
/// </summary>
public interface IConsole
{
    void WriteLine(string text);

    void WriteError(string text);
}

/// <summary>The console of the process.</summary>
public sealed class ConsoleOutput : IConsole
{
    public void WriteLine(string text) => Console.Out.WriteLine(text);

    public void WriteError(string text) => Console.Error.WriteLine(text);
}
