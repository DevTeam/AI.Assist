## While a person works in an IDE

There are three ways the map follows the code. They share one extractor, so they write the same
bytes, and only one of them has to be available.

| Path | Runs when | What it covers |
|---|---|---|
| **Source generator** (shipped as an analyzer) | the IDE compiles in design time, i.e. as you type | an edit before it is saved or built |
| **MSBuild task** | after `CoreCompile` and after `CompileDesignTime` | a `dotnet build`, CI, and any editor that does not run analyzers in design time |
| **`dotnet ai-assist watch`** | after a save, a delete, a rename, or a project or configuration file change | an editor that compiles only on demand |

What the generator does, in order:

1. It reads the settings of the project from the MSBuild properties the targets pass to the
   compiler (`build_property.*`). Without `AI_AssistProjectPath` it returns immediately.
2. It hashes the inputs — the sources, the references, the language version, the preprocessor
   symbols, `.editorconfig`, `.globalconfig`, `Directory.Build.props` and `.targets`, and the facts
   of a container generator — and compares that with `manifest.json` on disk.
3. Only if the fingerprint differs does it parse and bind the project, and even then it writes a
   file only when its bytes differ from what is already there.

So idle typing costs one hash, and a reader of `obj/ai/` never sees a modification time move for
nothing. The generator indexes the text of the compilation, not the file on disk, so the map of an
unsaved buffer describes the code in front of the person; and because that code may be half-written,
a design-time run reports no compiler diagnostics and writes a partial map instead of none.

A source generator cannot return a file, so the map is written to the disk while the compiler is
generating, and the generator registers one tiny source of its own that carries only a comment. A
write confined to `obj/ai/<Project>` that fails — a busy or read-only disk — is swallowed: the map is
a convenience, the code is the product. A compiler that cannot load the generator (an older Roslyn, a
duplicate copy of the assembly) ignores it, and the task after the build writes the same map, so the
map never depends on the generator being present.

The MSBuild target is deliberately not incremental. MSBuild treats a removed source as a missing
input rather than a stale output, so an incremental target would keep the card of a file that no
longer exists. The task decides by itself, and its fingerprint covers a file that disappeared, a new
`.editorconfig` in a subdirectory and a changed `.globalconfig`.

`watch` runs the same design-time build an IDE runs
(`dotnet msbuild <project> -t:Compile -p:DesignTimeBuild=true`
`-p:BuildingInsideVisualStudio=true -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true`),
once per project and at most once per 500 ms of quiet, and skips `obj`, `bin`, `artifacts`,
`node_modules`, `.git`, `.vs` and `.idea`. A change to `.editorconfig`, `.globalconfig`,
`Directory.Build.props` or `.targets`, `global.json`, or any `.csproj` in the tree rebuilds every
project it can affect. `Ctrl+C` stops it. It prints what changed and stays silent about projects that
were already current unless `--verbose` is given.

