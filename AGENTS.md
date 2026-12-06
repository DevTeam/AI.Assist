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

- The format is a contract: `src/AI.Assist.Abstractions` owns names and versions. Changing a field is
  a schema change, so bump `MapSchema.SchemaVersion` and keep the reader able to refuse an old file.
- The map is deterministic: `StringComparer.Ordinal`, UTF-8 without a byte order mark, `\n`,
  `InvariantCulture`, no absolute paths, no dates, no machine names, no bodies, no string literals.
- The map never invents: a generated file under `obj/` is compiled but not mapped, and a missing entry
  means "not indexed", not "does not exist".
- `obj/ai/` is build output. `.ai/` is a snapshot and changes only on `dotnet ai-assist publish`.
- A failed map never breaks a build, and a map of another generator version is rebuilt, not trusted.
- The sample projects are a consumer of the tool: they are built by `samples/Sample.slnx`, not with
  the solution, because they load the task assembly this repository produces.
- The tests cover the extraction path, the format and the installer. A bug in the map is a bug in the
  tests first.
