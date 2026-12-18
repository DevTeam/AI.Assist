using System;
using AI.Assist.Core;
using AI.Assist.Mcp;

namespace AI.Assist.Cli;

/// <summary>
/// Serves the directories of a run to an MCP client. The command line composes only the types of the tool
/// itself, and a setup of Pure.DI does not cross an assembly boundary, so the graph of the server
/// arrives here as a whole: the same rule the entry point follows for the graph of the map.
/// </summary>
public interface IMcpServers
{
    /// <summary>Runs the session of one directory until its input closes and returns the exit code.</summary>
    int Serve(string root);

    /// <summary>Runs the session of one directory with the write access the command line decided.</summary>
    int Serve(string root, bool allowWrites);

    /// <summary>
    /// Runs the session with the write access and the answer budget the command line decided. The answer
    /// budget is a value of the run for the same reason the write access is: how large an answer may be is
    /// a decision of the person who started the command, and a session started with a small one must
    /// honour it in every tool.
    /// </summary>
    int Serve(string root, bool allowWrites, int budget);

    /// <summary>
    /// Runs the sessions of a plan: the directories the command line declared, each with its own right to
    /// be changed, and the cap of sessions the server keeps open at once.
    /// </summary>
    int Serve(SessionPlan plan, int budget);
}

/// <summary>Starts the MCP server of a run on the standard streams of this process.</summary>
public sealed class McpServers : IMcpServers
{
    private readonly IServices _services;

    public McpServers(IServices services)
    {
        _services = services;
    }

    /// <summary>
    /// Nothing is written to the console here: the protocol owns the standard output of the process,
    /// and one line of prose printed there would break the session before it starts.
    /// </summary>
    public int Serve(string root) =>
        Serve(SessionPlan.Single(root, false), ResponseBudget.Default);

    /// <summary>
    /// Serves the directory and says whether a tool of this session may write a file of it. The flag
    /// is a decision of the person who started the command and is never a setting a client can send.
    /// </summary>
    public int Serve(string root, bool allowWrites) =>
        Serve(root, allowWrites, ResponseBudget.Default);

    public int Serve(string root, bool allowWrites, int budget) =>
        Serve(SessionPlan.Single(root, allowWrites), budget);

    public int Serve(SessionPlan plan, int budget) =>
        new Mcp.Composition(_services, budget).Hosts.Create(plan).RunAsync().GetAwaiter().GetResult();
}
