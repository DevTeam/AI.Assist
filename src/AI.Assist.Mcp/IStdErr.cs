using System;

namespace AI.Assist.Mcp;

/// <summary>
/// The error stream of a server process. A protocol owns its standard output: one line that is not a
/// JSON-RPC message breaks the session, so a server never receives the console of the tool and every
/// sentence it says about itself goes to the error stream of the process.
/// </summary>
public interface IStdErr
{
    void Write(string text);
}

/// <summary>The error stream of the process.</summary>
public sealed class StdErr : IStdErr
{
    public void Write(string text) => Console.Error.WriteLine(text);
}
