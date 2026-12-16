using DiDemo.Core;
using Pure.DI;

namespace DiDemo.App;

/// <summary>
/// The object graph of the demo. Every kind of binding the facts file reports is here: a singleton, a
/// transient, a default implementation and a second one behind a tag, and a root argument that turns
/// its root into a method.
/// </summary>
public partial class Composition
{
    public void Setup() => DI.Setup(nameof(Composition))
        // A root with an argument cannot be served by the Resolve methods of the composition.
        .Hint(Hint.Resolve, "Off")

        // The facts of this composition go to di.ndjson, which AI.Assist reads into its code map.
        .Hint(Hint.AiAssist, "On")

        // One instance for the whole composition: the report is dated once and the prices are read once.
        .Bind<IClock>().As(Lifetime.Singleton).To<SystemClock>()
        .Bind<IPriceList>().As(Lifetime.Singleton).To<PriceList>()

        // The order is filled by the caller and shared by every root of the composition.
        .Bind<Order>().As(Lifetime.Singleton).To<Order>()

        // The default formatter, and a second one a caller reaches by tag.
        .Bind<IOrderFormatter>().To<TextOrderFormatter>()
        .Bind<IOrderFormatter>("json").To<JsonOrderFormatter>()

        // Transient by default: a new service per request.
        .Bind<IOrderService>().To<OrderService>()
        .Bind<IReport>().To<Report>()

        // The percentage belongs to one entry point, so it is an argument of that root method.
        .RootArg<int>("percentOff")
        .Bind<IDiscount>().To<PercentDiscount>()

        .Root<Order>("Order")
        .Root<IPriceList>("Prices")
        .Root<IOrderService>("Service")
        .Root<IOrderFormatter>("Text")
        .Root<IOrderFormatter>("Json", "json")
        .Root<IReport>("Report")
        .Root<IDiscount>("Discount");
}
