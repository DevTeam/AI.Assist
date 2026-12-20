## Layout

```
src/AI.Assist.Abstractions   the contracts and DTOs of the format: entries, schema names, facts
src/AI.Assist.Common         the format implementation: NDJSON, hashing, paths, roles, facts writer
src/AI.Assist.Core           extraction and rendering: indexer, edges, cards, snapshot, installer
src/AI.Assist.Generator      the source generator that writes the map while an IDE compiles
src/AI.Assist.Tasks          the MSBuild task and build/AI.Assist.targets
src/AI.Assist.Cli            the ai-assist tool
src/AI.Assist                the package that adds the targets to a project
src/AI.Assist.Toolbox        task helpers for a repository build
agent-context                the files installed into a consumer repository
build                        console build of this repository, composed with Pure.DI
readme                       the templates README.md is generated from
docs                         the icon of the project
samples                      a consumer of the tool, built by samples/Sample.slnx
samples/DI.Demo              a consumer whose object graph is composed by Pure.DI, built by
                             samples/DI.Demo/DiDemo.slnx
tests                        tests of the extraction, the format, the generator and the installer
```

The generator is a separate assembly from the task, so the compiler loads it without the MSBuild
dependencies of the task: the package puts it in `analyzers/dotnet/cs/` next to `AI.Assist.Core.dll`,
`AI.Assist.Common.dll` and `AI.Assist.Abstractions.dll`, which are its only dependencies at compile time. Its Roslyn
reference is compile-only, because the IDE already runs a compiler and a generator that brought its
own would be rejected by the loader.

The samples are not a part of `AI.Assist.slnx`: they load the task assembly from this repository's
build output, and a solution build would rewrite that file while a sample build holds it.

