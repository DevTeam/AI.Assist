using ModelContextProtocol.Server;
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
/// </remarks>
public partial class Composition
{
    public void Setup() => DI.Setup(nameof(Composition))
        .Hint(Hint.ThreadSafe, "On")
        .Arg<Core.IServices>("services")
        .Arg<bool>("allowWrites")
        .Arg<int>("budget")
        .Bind<IStdErr>().To<StdErr>()
        .Bind<ISessionStatusReader>().To<SessionStatusReader>()
        .Bind<IMsBuild>().To<MsBuild>()
        .Bind<IProjectQuery>().To<ProjectQuery>()
        .Bind<IWriteAccess>().To<WriteAccess>()
        .Bind<IResponseBudget>().To<ResponseBudget>()
        .Bind<IChangePlans>().To<ChangePlans>()
        .Bind<IMcpHostFactory>().To<McpHostFactory>()
        .Root<IMcpHostFactory>("Hosts");
}
