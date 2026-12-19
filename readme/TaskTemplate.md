## Way 1: the MSBuild task

| | |
|---|---|
| What it is | `AI.Assist.Tasks.IndexTask`, run as the `AI_AssistIndex` target of your own build |
| Runs when | after `CoreCompile` and after `CompileDesignTime`: a `dotnet build`, CI, and an editor that does not run analyzers while a person types |
| Produces | `obj/ai/<Project>/`: `symbols.ndjson`, `files.ndjson` and `manifest.json`; a project of several frameworks gets one directory per framework |
| Needs | the `AI.Assist` package in the project; no other tool and no configuration |
| Cost | one pass over the sources of a project whose inputs changed; a build of an unchanged project writes nothing |

### Why it exists

A build is the one moment every editor, every CI runner and every teammate agree on the code. A task
of that build needs no analyzer, no watcher and no extra process: it reads the items and properties
MSBuild already computed, so the map it writes is exactly the code the compiler was given.

The target is deliberately not incremental. MSBuild treats a source removed from the project as a
missing input rather than as a stale output, so an incremental target would keep the card of a file
that no longer exists. The task decides by itself, and its fingerprint covers a file that
disappeared, a new `.editorconfig` in a subdirectory and a changed `.globalconfig`.

### When to use it

- The project is built anyway — a library, an application, a solution in CI. The map then costs one
  pass over the sources that changed and nothing else.
- The editor does not run analyzers in design time, or the agent works against a build taken from
  CI, a package or a worktree that was just checked out.
- You want one guarantee that holds everywhere: the build writes the map or reports why it could not.

### How to set it up

```bash
dotnet add package AI.Assist   # the task, its targets and the source generator
dotnet build                   # obj/ai/<Project>/ appears inside obj/
```

Nothing else is required. The package is an MSBuild task package: it has no `lib/` on purpose, so it
adds no reference to the compiled code of the project, and a project that does not install it
compiles exactly as before.

Three settings are worth knowing at this point; the rest are in
[the properties of the build](#properties-of-the-build).

```xml
<PropertyGroup>
  <!-- one coordinate system for every project of the repository -->
  <AI_AssistRepositoryRoot>$(MSBuildThisFileDirectory)</AI_AssistRepositoryRoot>
  <!-- a test project gets compact cards and no type listing -->
  <AI_AssistProjectRole>test</AI_AssistProjectRole>
  <!-- also refresh .ai/, for a directory shared with an agent -->
  <AI_AssistPublishOnBuild>true</AI_AssistPublishOnBuild>
</PropertyGroup>
```

A repository that builds the tool from its own sources imports
`src/AI.Assist.Tasks/build/AI.Assist.targets` instead of installing the package, and gets the same
result.

### What you gain

- **Every build, every editor.** The map is written by `dotnet build` and by the design-time build of
  any IDE, so the settings of one project need no per-editor story, and CI produces the same bytes as
  a developer's machine.
- **The build never breaks.** `AI_AssistContinueOnError` is `true`, and a busy or read-only directory
  is skipped with a low-importance message: the map is a convenience, the code is the product.
- **An unchanged project costs a hash.** The task compares the fingerprint of the sources, the
  references, the preprocessor symbols and the configuration files with `manifest.json` and returns as
  up to date, so a rebuild that changed nothing writes nothing and moves no modification time.
- **A deleted file is noticed**, which is the reason the target is not incremental.
- **The facts of a container generator** are read here and carried into the map, so the build that
  composes an object graph also reports it
  ([the facts](#facts-of-a-container-generator)).
- **A multi-targeted project** gets one map per framework, because each framework compiles its own
  set of declarations.

### What it costs

- **The map is as fresh as the last build.** An agent that asks about an edit nobody built reads the
  previous map. A build that stops before `CoreCompile` completes leaves the previous map in place.
- **A changed project is re-indexed from scratch.** The fingerprint saves the work of an unchanged
  build; it does not make a parse incremental inside a project.
- **Writing happens in the build process**, so a locked `obj/` means the step is skipped until the
  next build.
- **No bodies, no string literals, no generated files.** The map is an index; behaviour still needs
  the source ([determinism](#determinism-and-a-stale-map)).

