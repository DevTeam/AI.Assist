using System;
using System.Threading.Tasks;

namespace AI.Assist.Mcp;

/// <summary>
/// A session of one repository, as the command line starts it. The factory exists for the same reason
/// the watcher has one: the root of a repository is known at run time and not while the object graph is
/// composed, so the composition hands the command a factory and the command names the directory.
/// </summary>
public interface IMcpHostFactory
{
    /// <summary>The server of one repository root. It does not start until <c>RunAsync</c> is called.</summary>
    IMcpHost Create(string root);
}

/// <summary>An MCP server that serves one repository over the standard streams of the process.</summary>
public interface IMcpHost
{
    /// <summary>
    /// Serves the session until its input closes. Returns the exit code of the process, so a command
    /// line only has to print nothing and pass the value on.
    /// </summary>
    Task<int> RunAsync();
}
