# AI.Assist

Compile-time code map for AI agents: signatures, spans, dependency edges and file cards in a stable
NDJSON format, written by the build and published to `.ai/` on purpose.

## Build

`build` is the console build of this repository: one command per step, composed with Pure.DI.

```bash
build compile  # build the solution in Release
build test     # run the tests of the built solution
build pack     # create the NuGet packages in .packages/
build sample   # build samples/Sample.slnx and check that it wrote a map
build index    # write the map of this repository and publish it into .ai/
build watch    # keep obj/ai current while you edit
```

The CI workflows run exactly these commands, so a green local run and a green CI run mean the same
thing. The step that compiles the solution is called `compile`, not `build`, because the root command
of the tool itself is named `build`.

## Rules of the code

- The format is a contract: `src/AI.Assist.Abstractions` owns names, versions and DTOs, while
  `src/AI.Assist.Common` implements the format (NDJSON, hashing, paths, roles, facts reader/writer).
  Changing a field is a schema change, so bump `IMapSchema.SchemaVersion` and keep the reader able
  to refuse an old file.
- The map is deterministic: `StringComparer.Ordinal`, UTF-8 without a byte order mark, `\n`,
  `InvariantCulture`, no absolute paths, no dates, no machine names, no bodies, no string literals.
- The map never invents: a generated file under `obj/` is compiled but not mapped, and a missing entry
  means "not indexed", not "does not exist".
- `obj/ai/` is build output. `.ai/` is a snapshot and changes only on `dotnet ai-assist publish`.
- A failed map never breaks a build, and a map of another generator version is rebuilt, not trusted.
- The facts of a container generator (`di.ndjson`) are another tool's statement, not a derivation of
  the map: the map reads them, never re-validates a record against a declaration, and refuses a file
  whose `schema` or `assembly` does not match. `AI_AssistFactsPath` publishes where the file belongs
  and is visible to every analyzer as `build_property.ai_assistfactspath` whenever the map is on.
- The sample projects are a consumer of the tool: they are built by `samples/Sample.slnx`, not with
  the solution, because they load the task assembly this repository produces.
- The tests cover the extraction path, the format and the installer. A bug in the map is a bug in the
  tests first.

## Composition

Every object graph is composed by Pure.DI; a service is reached through its interface and never
through a static member, so no class of `src/` is static and no method of one is static either.

- `src/AI.Assist.Core` holds the single setup of the map (`Composition.cs`) and the root interface
  `IServices`, which is what a consumer asks for. Adding a service is a `Bind`, a property on
  `IServices` and the matching constructor parameter of `Services` — nothing else constructs it.
- The setup does not cross an assembly boundary: `src/AI.Assist.Cli` takes the graph as an `Arg`, and
  a command composes only the few types of the tool itself (`IConsole`, `ICommands`, `IWatcher`).
- MSBuild creates a task with a parameterless constructor, so `IndexTask` and `PublishTask` obtain
  `new Composition().Services` once per execution. That is the only construction left outside a setup.
- A host that owns its entry point — an MSBuild task, a source generator — may keep the `static`
  `Main` of the host, nothing of the map. A test builds implementations explicitly through
  `TestServices`; it does not use Pure.DI, because it asserts on one implementation.
- Constants of the format sit on the contract interface (`IMapSchema`, `IMapRoles`) as `const`, so a
  reader and a writer refer to the same name without a static class to hold it.
