using System.Threading.Tasks;

namespace AI.Assist.Mcp;

/// <summary>
/// The server of this process, as the command line starts it. The factory exists for the same reason the
/// watcher has one: the directories a run serves are known at run time and not while the object graph is
/// composed, so the composition hands the command a factory and the command hands it the plan.
/// </summary>
public interface IMcpHostFactory
{
    /// <summary>
    /// The server of the directories of a run. It does not start until <c>RunAsync</c> is called, so a
    /// command line that fails to build a plan starts no process that would answer half a session.
    /// </summary>
    IMcpHost Create(SessionPlan plan);
}

/// <summary>An MCP server that serves the sessions of a run over the standard streams of the process.</summary>
public interface IMcpHost
{
    /// <summary>
    /// Serves the sessions until its input closes. Returns the exit code of the process, so a command
    /// line only has to print nothing and pass the value on.
    /// </summary>
    Task<int> RunAsync();
}
