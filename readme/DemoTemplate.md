## Working with a container generator

`samples/DI.Demo` is a working example of the two things this repository is about: a compile-time
container composes an object graph, and the map carries that graph so an agent reads it instead of the
generated code. The demo is a domain project with no container, and an application project whose
composition is one `DI.Setup` call:

```csharp
DI.Setup(nameof(Composition))
    .Hint(Hint.Resolve, "Off")
    .Hint(Hint.AiAssist, "On")             // the facts of this graph go to di.ndjson
    .Bind<IClock>().As(Lifetime.Singleton).To<SystemClock>()
    .Bind<IOrderFormatter>().To<TextOrderFormatter>()
    .Bind<IOrderFormatter>("json").To<JsonOrderFormatter>()
    .RootArg<int>("percentOff")
    .Bind<IDiscount>().To<PercentDiscount>()
    .Root<IReport>("Report")
    .Root<IDiscount>("Discount");
```

A `dotnet build` of `samples/DI.Demo/DiDemo.slnx` writes two things next to the project: the generated
composition, which is code, and `obj/ai/Demo.App/di.ndjson`, which is what the map reads. After
`dotnet ai-assist publish` the snapshot holds the graph in `.ai/di/Demo.App.ndjson` and `MAP.md` gains
a section of its own:

```text
## Dependency injection

### Demo.App

Compositions: 1 · Roots: 7 · Bindings: 9 · Edges: 13

- root `Discount` — DiDemo.Core.IDiscount — takes 1 argument(s)
- `DiDemo.Core.OrderService` gets `DiDemo.Core.IOrderFormatter` from `DiDemo.Core.TextOrderFormatter`;
- `DiDemo.Core.Report` gets `DiDemo.Core.IClock` from `DiDemo.Core.SystemClock`;
```

That section answers a question an agent otherwise answers by reading generated code: which
implementation serves a contract, with which lifetime and which tag, and which roots a composition
exposes.

The demo names the versions it is built against in `samples/DI.Demo/Directory.Build.props`, because
it is a consumer of the published packages and not a project of this repository: `DemoPureDiVersion`
is the container and `DemoAiAssistVersion` is the map. A container version that does not know
`Hint.AiAssist` cannot build the demo, so the demo is not a part of `AI.Assist.slnx` and no step of
this build compiles it. Both packages come from the `Local` feed a developer registers once:

```bash
dotnet nuget add source C:\Projects\DevTeam\.nuget --name Local
dotnet build samples/DI.Demo/DiDemo.slnx -c Release
```

