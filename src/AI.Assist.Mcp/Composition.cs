using Pure.DI;

namespace AI.Assist.Mcp;

/// <summary>
/// The composition of the MCP server: the transport, the tools and the services of the map, in one
/// graph. A setup of Pure.DI does not cross an assembly boundary, so this assembly has its own, and the
/// services of the map arrive as the argument the command line already holds.
/// </summary>
/// <remarks>
/// The server is created here and not by a host builder of a general purpose framework: a second
/// container would be a second way of obtaining a service of the map, and every entry point of this
/// repository asks one composition for its objects.
/// <para>
/// The directories of a run and the right of each of them are not arguments of this graph: they are a
/// value the command line builds and hands to the factory, because a plan is known when the command
/// starts and a composition is composed once. What the graph holds is everything a session needs that
/// does not depend on the directory it serves.
/// </para>
/// </remarks>
public partial class Composition
{
    public void Setup() => DI.Setup(nameof(Composition))
        .Hint(Hint.ThreadSafe, "On")
        .Arg<Core.IServices>("services")
        .Arg<int>("budget")
        .Bind<IMcpReplies>().To<McpReplies>()
        .Bind<IStdErr>().To<StdErr>()
        .Bind<ISessionStatusReader>().To<SessionStatusReader>()
        .Bind<IMsBuild>().To<MsBuild>()
        .Bind<IProjectQuery>().To<ProjectQuery>()
        .Bind<IResponseBudget>().To<ResponseBudget>()
        .Bind<IMcpHostFactory>().To<McpHostFactory>()
        .Root<IMcpHostFactory>("Hosts");
}
