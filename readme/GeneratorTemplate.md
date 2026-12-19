## Way 2: the source generator

| | |
|---|---|
| What it is | `AI.Assist.Generator`, shipped as an analyzer of the `AI.Assist` package |
| Runs when | the design-time compilation an IDE performs as a person types; and any compiler that loads analyzers |
| Produces | the same `obj/ai/<Project>/` files the task writes, from the compilation the editor holds |
| Needs | the `AI.Assist` package, and an IDE whose compiler loads analyzers in design time |
| Cost | one hash per design-time compilation; a parse and a bind only when that hash differs |

### Why it exists

A person edits faster than they build. The design-time compilation of an IDE already holds the text
of an unsaved buffer, so a generator that runs there can describe the code in front of the person
without waiting for a save, a build or a second process. The map of the file being typed is therefore
already there for an agent that reads it.

A source generator cannot return a file, so this one writes to the disk while the compiler is
generating and registers one tiny source of its own that carries only a comment. Nothing reads that
source; it exists because a generator has to add something.

### When to use it

- A person and an agent work in the same working copy, and the question is about what the person is
  typing right now.
- The editor runs analyzers in design time — Visual Studio, Rider, VS Code with the C# extension.
  Nothing is configured for it: it comes with the package.
- The project is large enough that a full build after each edit is not what anyone does.

### How to set it up

```bash
dotnet add package AI.Assist
```

That is the whole setup. The package puts the generator in `analyzers/dotnet/cs/` next to the two
libraries that are its only compile-time dependencies, and the targets pass the settings it needs to
the compiler as `build_property.*` properties. Without `AI_AssistProjectPath` the generator returns
immediately, so a project that carries the assembly but not the targets compiles exactly as before.

An editor that compiles only on demand does not run it; give that repository
[`dotnet ai-assist watch`](#way-3-the-ai-assist-command) instead.

### What you gain

- **The map follows typing.** An edit appears in `obj/ai/` before it is saved, because the generator
  indexes the text of the compilation and not the file on disk.
- **Idle typing costs one hash.** The generator hashes the sources, the references, the language
  version, the preprocessor symbols, `.editorconfig`, `.globalconfig`, `Directory.Build.props` and
  `.targets`, and the facts of a container generator, and compares that with `manifest.json`. Only a
  different fingerprint is parsed and bound, and even then a file is written only when its bytes
  differ.
- **A half-written file is a partial map, not a failure.** A design-time run reports no compiler
  diagnostics and writes what it can, because the code a person is typing may not compile yet.
- **It cannot break a build.** A failed write to `obj/ai/` — a busy or read-only disk — is swallowed,
  and a compiler that cannot load the generator (an older Roslyn, a duplicate copy of the assembly)
  simply ignores it: the task after the build writes the same map.
- **The same bytes as the task.** Both call one extractor, so a map written while typing and a map
  written by `dotnet build` are comparable line by line.

### What it costs

- **It depends on the compiler of the editor.** An IDE that does not run analyzers in design time, or
  runs a Roslyn the generator cannot load, gets nothing from it; the task or `watch` is the fallback.
- **The work runs inside the compiler process.** The generator must stay fast, which is why it hashes
  before it parses: what it saves is idle compilations, not the first one after a real change.
- **Only `obj/ai/`.** It never writes `.ai/` or any tracked file: a snapshot stays a decision of the
  person who publishes it.
- **No design-time diagnostics.** A map of half-written code can name a declaration that no longer
  matches its body; the map is exact about spans of the compilation, not about whether that
  compilation would build.

