using System;
using AI.Assist.Core;

namespace AI.Assist.Cli;

/// <summary>
/// Serves one repository to an MCP client. The command line composes only the types of the tool
/// itself, and a setup of Pure.DI does not cross an assembly boundary, so the graph of the server
/// arrives here as a whole: the same rule the entry point follows for the graph of the map.
/// </summary>
public interface IMcpServers
{
    /// <summary>Runs the session until its input closes and returns the exit code of the process.</summary>
    int Serve(string root);
}

/// <summary>Starts the MCP server of a repository on the standard streams of this process.</summary>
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
        new Mcp.Composition(_services).Hosts.Create(root).RunAsync().GetAwaiter().GetResult();
}
