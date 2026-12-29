<!-- This file is generated from readme/HeaderTemplate.md and readme/*Template.md by
     `dotnet run --project ./build -- readme`. Edit those templates, not this file. -->

<p align="center">
  <!-- An absolute URL: the same readme is rendered by GitHub and by nuget.org, and only this form
       resolves a relative path in both places. -->
  <img src="https://raw.githubusercontent.com/DevTeam/AI.Assist/master/docs/icon.png" width="96" height="96" alt="AI.Assist icon">
</p>

<h1 align="center">AI.Assist</h1>

<p align="center">
  Compile-time code map for AI agents and for the people who work next to them.
</p>

[![NuGet](https://img.shields.io/nuget/v/AI.Assist)](https://www.nuget.org/packages/AI.Assist)
[![License](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
![GitHub Build](https://github.com/DevTeam/AI.Assist/actions/workflows/main.yml/badge.svg)

A build writes a map of the code — signatures, locations, dependencies, file cards — and an agent
reads that map instead of listing folders and loading whole files.

One extractor writes it, and four things run that extractor or answer from it: an MSBuild task of your
own build, a source generator of the compiler, the `ai-assist` command, and an MCP server that answers
from a compilation. They produce the same bytes, so a project may use one, several or all of them, and
each is described below in the same shape.

## Quick start

```bash
dotnet add package AI.Assist          # the map is written by the build of this project
dotnet build                          # obj/ai/<Project>/ appears inside obj/
dotnet tool install -g AI.Assist.Cli  # the ai-assist command
dotnet ai-assist init                 # once: a marked block in AGENTS.md and CLAUDE.md,
                                      # the code-map skill, and .ai-assist.json
dotnet ai-assist publish              # .ai/ for the repository, from the last build
```

After this an agent opens `.ai/MAP.md` first, filters `.ai/symbols/<Project>.ndjson` for a
declaration, and reads the source at the entry's `span`. Nothing else has to be configured: the
package brings the MSBuild task, its targets and the source generator.

Nothing changes for a project that does not install the package: `obj/ai/` is not created for it,
and the generator stays quiet because the MSBuild properties it reads are absent.

This is the shortest path through all four ways at once. Each one can also be used on its own, and
the next section says which is which and what each costs.

## Packages

The repository publishes four packages, and a consumer installs only what it uses:

| Package | Targets | Install | What it is |
|---|---|---|---|
| `AI.Assist` | `netstandard2.0` | `dotnet add package AI.Assist` | Compile-time code map for AI agents: signatures, spans, file cards and dependency edges in a stable NDJSON format. Add this package to a project to write its code map into obj/ai/ after a build, then publish the snapshot with the ai-assist tool. |
| `AI.Assist.Cli` | `net10.0, net11.0` | `dotnet tool install -g AI.Assist.Cli` | Command line of AI.Assist: install the agent guidance, publish the code map snapshot and verify that it is fresh. |
| `AI.Assist.Abstractions` | `netstandard2.0` | `dotnet add package AI.Assist.Abstractions` | The contracts and DTOs of the code map of AI.Assist: entries, file cards, manifests, schema names and the facts a container generator reports. Reference it to write map files; the implementations are in AI.Assist.Common. |
| `AI.Assist.Common` | `netstandard2.0` | `dotnet add package AI.Assist.Common` | Implementation of the code map format of AI.Assist: NDJSON, hashing, paths, role classification and reading and writing the facts a container generator reports. |

A project that adds `AI.Assist` gets the map from its own build: the package carries the MSBuild
task, its targets and the source generator, and it has no `lib/` on purpose, so it adds no reference
to the compiled code of a consumer. That is why the two libraries next to it, `AI.Assist.Core` and
`AI.Assist.Tasks`, are never installed on their own: each travels inside the package that needs it.

`AI.Assist.Abstractions` and `AI.Assist.Common` are the exception and the only packages of the four
that are libraries a consumer references. `AI.Assist.Abstractions` owns the contracts and DTOs —
entries, file cards, manifests, schema names and the facts a container generator reports — and has
no NuGet dependencies; `AI.Assist.Common` implements the format — NDJSON, hashing, paths, role
classification and the facts reader and writer — so a tool outside this repository writes the same
files and reads them back with the same code. Version them with care: a change of a field is a
change of the format.

`AI.Assist.Cli` is the `ai-assist` tool. It is the only thing that has to be installed to use the
command, and it carries the MCP server of the `mcp` command inside its assembly, so no second tool is
needed for an editor or an agent that asks the repository over the protocol.

The packages come from `build pack`, which writes them to `.packages/`; the section below says how
they reach a feed.

The two libraries that are not in the table, `AI.Assist.Core` and `AI.Assist.Mcp`, add nothing to a
consumer's project. A new package is a name in `Directory.Build.props`, a project of `src/` and one
entry in the pack step, and this table follows them all.

## The four ways to use it

One extractor writes the map. Four things run it or answer questions from it: a task of your own
build, a source generator of the compiler, the `ai-assist` command, and an MCP server that answers
from a compilation. They write the same bytes, so a project may use any of them, and only one of them
has to be available.

| Way | What you install | When it runs | What it gives you |
|---|---|---|---|
| [MSBuild task](#way-1-the-msbuild-task) | `AI.Assist` package | your build, including CI | `obj/ai/` after every build, in every editor |
| [Source generator](#way-2-the-source-generator) | the same package | the design-time compilation of an IDE | `obj/ai/` that follows typing, before a save |
| [`ai-assist` command](#way-3-the-ai-assist-command) | `AI.Assist.Cli` tool | on demand, or `watch` after a save | the `.ai/` snapshot, the agent guidance, a freshness check |
| [MCP server](#way-4-the-mcp-server) | the same tool | a question of a client | answers from a compilation, not only from the last build |

Every section below has the same shape — a summary table, why it exists, when to use it, how to set it
up, what you gain, what it costs — so two ways can be compared paragraph by paragraph.

### How they fit together

- `obj/ai/` is build output and is never committed. `.ai/` is a snapshot, and only `publish` writes
  it, so a build never touches a tracked file.
- The package starts two of the four at once: it carries the task and the generator, they share one
  extractor, and each writes a file only when its bytes differ from what is on disk. Two ways running
  side by side therefore cannot disagree, and the slower one costs nothing extra.
- `dotnet ai-assist watch` is a command, but it is the third trigger that keeps `obj/ai/` current: it
  serves an editor that compiles only on demand. It is described with the command because a reader
  meets it as one tool.
- No way depends on another. A compiler that cannot load the generator ignores it and the task writes
  the same map after the build; a project that never installs the tool still gets `obj/ai/`; a
  repository without a build has nothing to publish and `publish` says so.
- What none of them changes: the map holds declarations, paths and edges, never bodies and never
  string literals. A generated file under `obj/` is compiled but not mapped, and a missing entry means
  "not indexed", not "does not exist".

### When the map pays

Turn the map on when the answers you need are references or counts — *where is this declared, who
calls it, what breaks if I change this signature, how is the solution laid out* — and when the
questions come in a series, so the build is paid once for many answers.

Skip it when the answers are meanings. An agent asked what a method does reads the source either way
and only adds a lookup in front of it. A single short question is the other case to think about: in
the measurement below the ten of them took 2.7 calls each against 1.7 for a question of the longer
set, because the lookup and the source read are both paid for one fact.

### Which one to choose

| Your situation | The way |
|---|---|
| an agent and a person work in the same working copy | the source generator, with the task as the guarantee behind it |
| the editor compiles only on demand | `dotnet ai-assist watch` |
| CI, or a teammate who clones the repository and should not have to build it | a committed `.ai/`, written by `publish` |
| CI has to fail when the snapshot no longer matches the sources | `verify` |
| an agent has to be told how to read the map at all | `init` |
| the question is about code that has not been built yet — an unsaved edit, an overload, a use inside a body, a diagnostic | the MCP server, with `session_load` |
| the client is an agent that can call MCP tools and should not have to read files at all | the MCP server |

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

## Way 3: the `ai-assist` command

| | |
|---|---|
| What it is | the `AI.Assist.Cli` .NET tool, command `ai-assist` |
| Runs when | you run it: once per release, in CI, or as `watch` while you edit |
| Produces | `.ai/` (a snapshot), the agent guidance of `init`, and `obj/ai/` in the case of `watch` |
| Needs | `dotnet tool install -g AI.Assist.Cli`; the map of a build for everything but `watch` |
| Cost | one process start, milliseconds for a status query; a design-time build per changed project for `watch` |

### Why it exists

Two things a build cannot do. It cannot write a tracked snapshot — a build that edits a file under
version control is a build nobody trusts — and it cannot decide that an agent should be told how to
read the map. Both are decisions of a person at a moment of their choosing, so both are commands.

### When to use it

- **`init`** — once per repository, to put the reading protocol where an agent looks for it: a marked
  block in `AGENTS.md` and `CLAUDE.md`, the `code-map` skill and a manifest of what the tool owns.
- **`publish`** — when a `.ai/` snapshot has to exist for an agent, a teammate or CI, built from the
  last build.
- **`verify`** — as a CI gate that fails when `.ai/` no longer matches the sources.
- **`status`** — to see which work directories exist, what they hold and whether the snapshot is
  fresh.
- **`watch`** — for an editor that compiles only on demand, so `obj/ai/` still follows a save.
- **`remove`** — to take the guidance back out, keeping every file you edited.
- **`mcp`** — to serve the repository to an MCP client: [the next way](#way-4-the-mcp-server).

### How to set it up

```bash
dotnet tool install -g AI.Assist.Cli
dotnet ai-assist init      # once: AGENTS.md, CLAUDE.md, the skill, .ai-assist.json
dotnet build               # the map, written by the task of the package
dotnet ai-assist publish   # .ai/, for the repository
```

The full set of commands, and the options that apply to all of them:

| Command | What it does |
|---|---|
| `dotnet ai-assist init` | install the agent guidance and the code-map skill into a repository |
| `dotnet ai-assist mcp` | serve the declared directories to an MCP client over stdin and stdout |
| `dotnet ai-assist publish` | build .ai/ from the obj/ai/ of the last build |
| `dotnet ai-assist remove` | remove the files this tool installed, keeping the ones you edited |
| `dotnet ai-assist status` | show the work directories and whether the snapshot is fresh |
| `dotnet ai-assist verify` | exit with 1 when .ai/ does not match the current sources |
| `dotnet ai-assist watch` | keep obj/ai/ current while you edit, without a full build |

Options: `--root <directory>` starts from another directory instead of the current one;
`--budget <characters>` sets the upper bound of `MAP.md` (at least 1000, 15000 by default), and of one
answer of `mcp` (at least 1000, 12000 by default);
`--dry-run` makes `init` and `remove` report what they would do and write nothing; `--verbose` makes
`watch` also report the projects that were already up to date.

`init` writes one marked block into `AGENTS.md` and into `CLAUDE.md`, the `code-map` skill and its
references into `.agents/skills/` and `.claude/skills/`, and an ownership manifest `.ai-assist.json`.
It is idempotent, and a file it does not own is reported as a conflict and left untouched; `remove`
takes back only the files whose content is still the one it wrote.

The repository root is the nearest directory up from `--root` that has a `.git` or a solution
(`*.slnx`, then `*.sln`); a directory with neither is used as is, so the tool also works in a folder
that is not a repository. A revision is `git rev-parse HEAD`, plus `-dirty` when the work tree has
changes, and `nogit` when git is absent or the directory is not its repository.

Exit codes: `0` for success; `1` for a stale or missing snapshot, for `publish` without a work
directory, and for an `init` conflict; `2` for a usage error; `3` when the guidance is not embedded in
the build.

`watch` runs the same design-time build an IDE runs
(`dotnet msbuild <project> -t:Compile -p:DesignTimeBuild=true`
`-p:BuildingInsideVisualStudio=true -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true`),
once per project and at most once per 500 ms of quiet, and skips `obj`, `bin`, `artifacts`,
`node_modules`, `.git`, `.vs` and `.idea`. A change to `.editorconfig`, `.globalconfig`,
`Directory.Build.props` or `.targets`, `global.json`, or any `.csproj` in the tree rebuilds every
project it can affect. `Ctrl+C` stops it. It prints what changed and stays silent about projects that
were already current unless `--verbose` is given.

### What you gain

- **A snapshot an agent can read without a build.** `.ai/MAP.md` is the short overview, `.ai/symbols/`
  the full set of declarations, `.ai/files.ndjson` the cards, and `.ai/MANIFEST.json` the schema
  version, the revision and the fingerprint each file was built from.
- **A freshness you can check.** `verify` exits with `1` when the snapshot was built from another
  revision, another fingerprint, another schema version or other facts — so no agent reads a map of
  code that has already changed.
- **Guidance that is installed, not described.** `init` puts the reading protocol where an agent looks
  for it, and the round trip is honest: a file the tool does not own is a conflict, and `remove` takes
  back only files whose content is still the one it wrote.
- **A budget.** `--budget` bounds `MAP.md` (15000 characters by default), so the first file an agent
  opens cannot flood a context, and the full list stays in `.ai/symbols/`.
- **`watch`** keeps `obj/ai/` current for an editor that compiles only on demand, and says which
  project it refreshed.

### What it costs

- **A second thing to install** beside the package. It is the same command for a person, a script and
  CI, so one tool covers setup, publishing and checking.
- **`publish` is a decision, not a side effect.** `.ai/` is only as fresh as the last run, and
  `AI_AssistPublishOnBuild` exists for a repository that would rather have the build refresh it.
- **A snapshot in a commit.** `.ai/` is tracked on purpose, so its diff is a diff of the map: for a
  large solution that is a real amount of text, and `verify` in CI is what keeps it worth reading.
- **`watch` costs a design-time build per changed project**, so it suits the editor that needs it and
  is unnecessary where the generator already runs.

## Way 4: the MCP server

| | |
|---|---|
| What it is | the `mcp` command of the same tool: a Model Context Protocol server over stdin and stdout |
| Runs when | a client asks; it compiles nothing until a tool asks it to |
| Produces | answers from `obj/ai/` and `.ai/` at first, and from a compilation after `session_load` |
| Needs | `AI.Assist.Cli`, and a client that can start an MCP server |
| Cost | no compiler for a status query; seconds per project for `session_load`; writes only with a directory declared writable |

### Why it exists

The map describes the code of the last build. Some questions are about the code as it is now — an
overload the compiler resolved, a use inside a method body, a diagnostic, a rename preview — and no
file on disk can answer them. The server closes that gap without a second idea of what a declaration
is: an answer of a session is named by the same documentation id, carries the same signature and the
same span as a line of `symbols.ndjson`, so the two can be compared without translating one into the
other.

### When to use it

- The client can call MCP tools, and the question is about the code as it is now rather than about the
  last build: an unsaved edit, a use inside a body, `diagnostics`, `impact`, `rename_preview`.
- The answer has to be a preview of a change with exact ranges, applied only if every file is
  unchanged since the preview.
- A single session should serve several repositories, each with its own right to be read or changed.

The protocol itself owns the standard output of the process, so every diagnostic goes to the standard
error stream and nothing else may be printed there.

### How to set it up

Register the command in the MCP settings of the client:

```bash
dotnet ai-assist mcp                     # the repository of the current directory
dotnet ai-assist mcp --root C:\src\A --writable-root C:\src\B --max-sessions 8 --budget 20000
```

- `--root <directory>` declares one directory to serve read-only; repeat it for several. Without any
  `--root` the server serves the repository of the current directory, which is what a client that
  predates sessions gets.
- `--writable-root <directory>` declares one a tool may change. `--allow-writes` makes a single
  `--root` writable and is refused beside several, because it does not say which of them it is about.
- `--max-sessions <count>` is how many sessions stay open at once, 32 by default; past that number the
  least recently used one is dropped and compiled again on its next call.
- `--no-map-fallback` refuses a question the loaded compilations cannot answer instead of answering
  it from the map of the last build. Such an answer carries `tier: refused` and a reason naming the
  flag, so a caller can tell a refusal from an empty result.
- `--budget <characters>` bounds the text of one answer, 12000 by default.

Each directory becomes a session named after its repository, and `sessions_list` reports the ids to
pass as `session`; omit `session` when the server serves one directory. A session that was not
declared is refused with the list of the ones that were, because the right to read and write a
directory belongs to the person who started the command.

### The tools it publishes

Every tool takes a `session` when the server serves several directories.

| Tool | What it answers |
|---|---|
| `add_using_preview` | Preview a using directive |
| `apply_change` | Apply a previewed change |
| `call_graph` | What a member calls |
| `check_code` | Check code before writing it |
| `data_flow` | What a region reads and writes |
| `diagnostics` | Diagnostics |
| `find_references` | Find references |
| `find_symbol` | Find symbols |
| `format_preview` | Preview a format |
| `get_symbol` | Describe a declaration |
| `validate_change` | Recheck all files and ranges of an outstanding plan without writing |
| `find_unused_symbols` | Find private members without bound references in one loaded project |
| `impact` | References, implementations and affected test projects |
| `extract_method_preview` | Extract a range of complete statements into a local function |
| `move_type_preview` | Move a top-level type to an existing file of the same namespace and project |
| `change_signature_preview` | Add one optional parameter to a method |
| `organize_usings_preview` | Sort simple file imports and remove compiler-reported unnecessary ones |
| `infer_type` | Infer the type of an expression |
| `members` | Members of a type |
| `outline` | Outline of a file |
| `overrides` | What implements or overrides a declaration |
| `rename_preview` | Preview a rename |
| `resolve_at` | Resolve a position |
| `session_load` | Load a compilation |
| `session_status` | Session status |
| `sessions_list` | List sessions |
| `symbol_at` | Declaration at a position |
| `type_hierarchy` | Type hierarchy |
| `usings` | Using directives of a file |

### What you gain

- **Freshness.** After the initial load, semantic queries and `session_status` refresh known
  source edits and dependent compilations in memory. A source batch advances the session
  generation once. Unaffected projects retain their previous generation. Compare generations
  only within the same live session. A repeated load can reuse unchanged projects.
- **Build inputs.** New or removed inputs and changes to build settings require explicit
  `session_load` on a trusted project. Loading can execute MSBuild targets. Check `code`,
  `nextAction` and `stale`. A refused diagnostic response is not a clean build.
- **Navigation.** Use `get_symbol.locations` for all partial declarations and `outline` for
  top-level Program files. For expression-bodied members, request one member at a time.
  A range across multiple expression bodies reports `ambiguous_region`.
- **Plan lifetime.** A plan belongs to a live session. Check `valid` before applying it.
  Inspect results for `plan_applied`. Preview again for `plan_stale`, `plan_evicted` or
  `plan_unknown`. The server remembers the last 32 evictions and 32 consumed IDs.
  Older IDs and IDs from a previous session can be unknown.
- **Previews instead of writes.** A change is previewed as an exact list of ranges and applied only if
  every file is unchanged since the preview and every range still holds the text the plan predicted;
  otherwise nothing is written at all. An applied plan returns `undoPlanId`, and the undo is a plan
  like any other, so it refuses a file that changed after the write.
- **A bounded answer.** A list is cut twice — by the record limit asked for and by `--budget` — and
  `cutBy` says which of the two stopped it, so a caller sees that a larger limit would not help and
  continues by the cursor. A cursor names a record and not an offset, so a continued answer neither
  repeats nor skips one.
- **Honest gaps.** A declaration outside the loaded projects is answered from the map with a reason
  rather than reported as unused, and `diagnostics` runs the compiler alone, so a clean answer is not
  a project without analyzer warnings.

### MCP response contract

Each tool returns a JSON object in `structuredContent` and the same JSON in its text block.
Existing tool fields stay at the top level. For example, a rejected plan can return the
following fields alongside its edit counts and project information.

```json
{
  "status": "refused",
  "code": "plan_stale",
  "reason": "The compilation changed after the plan was made. Preview again.",
  "nextAction": "preview_again",
  "tier": "compilation",
  "generation": 12,
  "stale": false,
  "applied": false,
  "valid": false
}
```

| status | Meaning |
| --- | --- |
| `ok` | The request completed. An empty list can be a valid result. |
| `not_found` | The requested symbol, type or location could not be identified. |
| `partial` | Some data is unavailable, ambiguous or stale. Check the domain fields before retrying. |
| `refused` | The request could not proceed under the current conditions. |
| `error` | Invalid arguments, session selection or execution failure. MCP sets `isError`. |

Use `code` and `nextAction` for decisions. Empty strings indicate no specific code or
recommended action. `reason` is human-readable and can include guidance on successful calls.
The tier describes the source of the answer. Session-wide listings use `session`. Generation
zero indicates no compilation generation is attached. `stale` describes the workspace.
A plan may be stale even when the workspace is current. If `applied` is true and the code is
`refresh_required`, reload the trusted project without repeating the write.
Cancellation and JSON-RPC protocol errors are handled outside the tool reply contract.

### What it costs

- **A client that speaks MCP.** Without one, the files of `.ai/` and the commands of the tool cover
  the same questions about the last build.
- **`session_load` takes seconds per project.** Load the one project the question is about, not the
  solution, and call `session_status` first.
- **Only the projects it loaded are covered.** `impact` and `find_references` describe those and their
  textual uses, and they say so in `reason`; a use found by reflection is not there.
- **Writes need a decision on the command line.** Neither a setting nor a message of the client can
  grant it: only `--writable-root`, or `--allow-writes` for a single root.

## What the map holds

The map holds declarations, not bodies: an entry says where a member is, what its comment says it
does and what it touches, so the reader opens exactly one file at exactly one line.

An XML comment is not copied into the map as markup. Its summary, parameters, result, exceptions and
remarks become one description, `<inheritdoc/>` is resolved to the member it inherits from, and a
`<see cref="..."/>` becomes an edge to the declaration it names — a link, not prose a model has to
resolve by search.

### What a build writes

| Path | Written by | Role |
|---|---|---|
| `obj/ai/<Project>/symbols.ndjson` | build | one declaration per line, ordered by documentation id |
| `obj/ai/<Project>/files.ndjson` | build | one card per file: sha256, size, lines, public symbols, summary |
| `obj/ai/<Project>/manifest.json` | build | the fingerprint of the inputs that produced the map |
| `obj/ai/<Project>/di.ndjson` | a container generator | the compositions it reported, copied here from the build |

### What a snapshot writes

| Path | Written by | Role |
|---|---|---|
| `.ai/MAP.md` | `publish` | the short overview an agent reads first (bounded budget) |
| `.ai/symbols/<Project>.ndjson` | `publish` | one file per project, the whole set of declarations |
| `.ai/files.ndjson` | `publish` | the cards of every project in one file |
| `.ai/di/<Project>.ndjson` | `publish` | the same facts, published with the snapshot |
| `.ai/MANIFEST.json` | `publish` | schema version, generator version, revision, fingerprints, counters |
| `.ai/AGENTS.block.md` | `publish` | the instruction block, for a repository that reads it from the snapshot |

A project built for several frameworks writes one directory per framework below `<Project>`, and
`publish` writes one symbol file per framework: each framework compiles its own set of declarations.

`obj/ai/` is build output and never committed. `.ai/` is a snapshot that a person publishes, so a
build never touches tracked files. `obj/ai/` describes the code as of the last build or design-time
compilation; `.ai/` describes the code at the moment of the last `publish`, and says so through its
`revision`.

What `MAP.md` holds, in this order: the projects with their role and counters, the header line with
the number of declarations, symbol rows and documented declarations, the public types of each project
grouped by directory with their documentation, and — when a container generator reported one — the
root and edge listing of its compositions. A test project gets a one-line card per file instead of its
types. The listing of types receives the space the other sections leave and divides it between
projects, so a big solution loses detail evenly instead of losing every project behind the first one;
a project whose listing is cut says how many declarations it left out. The whole document is still cut
at `--budget` characters (15000 by default) on a line boundary and says so, and the full list stays in
`.ai/symbols/`.

## Properties of the build

The targets read these properties; a repository sets them in `Directory.Build.props` and a project
overrides them in its own file.

| Property | Default | Meaning |
|---|---|---|
| `AI_AssistContinueOnError` | `true` | a broken map never breaks the build |
| `AI_AssistEnabled` | `true` | turns the map off for one project |
| `AI_AssistFactsPath` | `$(AI_AssistWorkDirectory)/di.ndjson` | where a container generator writes the facts of its compositions; also visible to every analyzer as `build_property.ai_assistfactspath`, set whenever the map is on |
| `AI_AssistProjectRole` | `empty` | _src_, _test_, _docs_ or _other_; a test project gets compact cards, no reverse edges and no type listing in `MAP.md` |
| `AI_AssistPublishOnBuild` | `false` | also refresh `.ai/` after a build, so a directory shared with an IDE always holds the snapshot of the code as it is now |
| `AI_AssistRepositoryRoot` | `the project directory` | the directory every path in the map is relative to; set it once in a repository to get one coordinate system for all projects |
| `AI_AssistRevision` | `empty` | value stored in `revision`, normally set by CI |
| `AI_AssistWorkDirectory` | `$(BaseIntermediateOutputPath)ai/<Project>/$(TargetFramework)` | where the map of this project lands |

## Facts of a container generator

A compile-time container knows the object graph exactly, so it can report it instead of leaving an
agent to read generated code. AI.Assist owns the format of that report, and a container package
writes it: with Pure.DI it is the `Hint.AiAssist` setup hint.

```csharp
DI.Setup("Composition")
    .Hint(Hint.AiAssist, "On")
    .Bind<IService>().To<Service>()
    .Root<IService>("Root");
```

The generator writes `di.ndjson` to `$(AI_AssistFactsPath)`, which the build publishes and passes to
the compiler as `build_property.ai_assistfactspath`; the property is set whenever the map is on,
whether or not the project uses the generator of this package. The generator does not reference
AI.Assist and does not need it installed: without the property it falls back to
`obj/ai/<Project>/<framework>/di.ndjson`, or `obj/ai/<Project>/di.ndjson` for a project that names one
framework.

The map reads the file as the generator's own statement and never re-derives it from Roslyn. A file
of another `schema`, `generator` or `assembly` is refused with a reason and reported as a diagnostic
of the map; a missing file is a normal state, and a project without facts keeps exactly the three
files it had. `publish` copies the facts into `.ai/di/` as they are — not re-rendered, so the
fingerprint inside the file keeps matching the build — and `verify` reports a snapshot whose facts no
longer match the work directories. The record reference is in
[the format](agent-context/skills/code-map/references/format.md).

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

## What it gives an agent

Measured on one solution — 583 C# files, no container — with the same model, the same commit, and
`.ai/` as the only difference between the arms. Every answer was judged against a key written first.

| | Without `.ai/` | With `.ai/` |
|---|---|---|
| 57 questions, one scenario each | 42 (74 %) | **53 (93 %)** |
| 10 short single-fact questions | 7 | **10** |

The gain is one kind of question. Where the answer *is* a location, a count or an edge, the map
answers it directly; where the answer is a behaviour, it cannot:

| Asked about | Without | With |
|---|---|---|
| declarations, files, line spans, counters | 5/8 | **8/8** |
| reverse edges, usages, implementations | 6/8 | **8/8** |
| the map's own contents | 1/6 | **6/6** |
| method bodies, behaviour, exceptions | 8/8 | 8/8 |

Both arms read the sources to explain what a method does. The map removes the search, not the
reading: finding the callers of one method took two calls with it — read the `usedBy` edge, confirm
in the source at its `span` — and three without it.

### What it saves

The same 57 questions, counted from the tool calls of both arms:

| | Without `.ai/` | With `.ai/` |
|---|---|---|
| tool calls | 117 | **94 (−20 %)** |
| lines of tool output that entered the context | 3306 | **2443 (−26 %)** |
| searches over the sources | 39 | **14** |
| distinct paths and patterns looked up | 103 | **76** |

The saving is in what reaches the model, not in what is touched on disk. With the map an agent
parses the symbol files inside a script and passes one compact answer back — 106 000 lines were read
that way in this arm and never became context — where without it every lookup returns a block of
source text that stays in the conversation for the rest of the session. That is why the same work
costs a quarter less context: the fetched text is not re-sent with every later step.

### The skill on top of the data

`dotnet ai-assist init` also installs a skill. On the same map it changed one answer out of 57
(53 → 54) and cost a quarter more calls, and on the ten short questions it changed none for the
better (10 → 9). It earns its place by teaching *how* to read the map rather than by knowing more:
an agent with it stops parsing whole symbol files (97 000 lines parsed in bulk without it, none with
it) and filters them by `file` instead.

### What the numbers do not cover

The numbers come from one library, one model and 67 questions, so the direction of the difference is
solid and the percentages are not. The solution had no container, so the section that answers "which
implementation serves a contract, with which lifetime and tag" — the facts of a container generator —
was never exercised here and adds to the result above.

## Determinism and a stale map

Paths are relative to the repository root with forward slashes, records are sorted with
`StringComparer.Ordinal`, files are UTF-8 without a byte order mark and use `\n`. The map contains no
absolute paths, no dates, no machine names, no method bodies and no string literals, so two people
building one commit get the same bytes.

A stale map is worse than a missing one, so every artifact carries the fingerprint of its inputs:
`verify` refuses a snapshot that no longer matches, a reader may trust `obj/ai/` whose fingerprint
matches the sources, and the task rebuilds a map written by another generator version instead of
trusting it. A missing entry means "not indexed", not "does not exist": generated files under `obj/`
are compiled but not mapped, and so are local functions and `partial` members of another project.
What to do when the map is stale or absent is in
[the protocol](agent-context/skills/code-map/references/protocol.md).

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

## Build and packages

The build of this repository is a .NET console application, so a local step and a CI step are the
same command. The list below is the set of commands the build registers:

```bash
dotnet run --project ./build -- compile   # Build the solution
dotnet run --project ./build -- index     # Write the map of this repository
dotnet run --project ./build -- pack      # Create NuGet packages
dotnet run --project ./build -- readme    # Generate README.md from readme/*Template.md
dotnet run --project ./build -- sample    # Build the sample solution and check its map
dotnet run --project ./build -- test      # Run the tests
dotnet run --project ./build -- tool      # Install the local tool package
dotnet run --project ./build -- verify    # Verify that the .ai/ snapshot matches the sources
dotnet run --project ./build -- watch     # Keep obj/ai current while you edit
```

`AI_ASSIST_VERSION` stamps a version into the packages and into the generator version of the map.

**Check** (`main.yml`) runs on every push to `master` and on every pull request: the solution
builds and its tests run once per framework of the tool (`net10.0` and `net11.0`, in parallel, one
job per framework on `ubuntu-latest`), and the `net11.0` job also runs `verify` as a gate that
fails when `.ai/` no longer matches the sources. A separate `check-windows` job builds and tests
the `net11.0` framework on `windows-latest`, so the task, the command line and the watcher are
checked on the platform most of their users work on. Then the packages pack once, the sample
consumer builds against them and their identity and contents are validated, kept as the
`nuget-packages` artifact.

**Release** (`packages.yml`) runs on a version tag such as `1.0.0` or `1.0.0-preview.1` — canonical
SemVer, no `v` prefix — or manually by **Actions → Release → Run workflow** with the version in
`tag`; a manual run without that tag builds the selected branch and cannot publish. The workflow
builds and tests the tagged commit once per framework of the tool in parallel, packs the packages
with the tag version, packs and validates the MCP Bundle with the `mcpb` build target, validates
their identity and contents, and keeps the NuGet and MCP Bundle artifacts for 30 days. The
`server.json` artifact records the GitHub Release URL and the exact SHA-256 of the `.mcpb` file for
MCP Registry metadata.

Publishing is a separate job and never happens automatically: it runs only when a manual run has
`publish` checked, and only for a version that has a tag. It needs the `NUGET_USER` secret and the
`nuget` environment; existing versions are skipped, so a partial publication is resumed by rerunning
the job. Every version tag creates a GitHub Release with the `.mcpb` asset; prerelease versions such
as `1.0.0-beta07` are marked as prereleases. Publishing MCPB metadata to MCP Registry needs the
separate `registry_publish` switch and the protected `mcp-registry-publish` environment, and runs
after the GitHub Release exists. Until a release is asked for, a tag just produces the artifact and
GitHub Release.

## Built with

<table>
<tr>
<td width="50%" valign="top" align="center">
  <img src="https://raw.githubusercontent.com/DevTeam/dotnet-matrix/afa683e8565b16e24b26b6df277d3244c4d50672/readme/built-with/pure-di.png" width="72" height="72" alt="Pure.DI logo">
  <h3><a href="https://github.com/DevTeam/Pure.DI">Pure.DI</a></h3>
  <p align="left">Composes the console build of this repository: one target per step, bound at compile time.</p>
  <p><a href="https://www.nuget.org/packages/Pure.DI">NuGet</a></p>
</td>
<td width="50%" valign="top" align="center">
  <img src="https://raw.githubusercontent.com/DevTeam/dotnet-matrix/afa683e8565b16e24b26b6df277d3244c4d50672/readme/built-with/ai-client.svg" width="72" height="72" alt="AI Client logo">
  <h3><a href="https://github.com/DevTeam/AI.Client">AI Client</a></h3>
  <p align="left">The agent that reads this map and follows its protocols while changing code.</p>
  <p><a href="https://ai.dev-team.org/">Website</a></p>
</td>
</tr>
</table>

## License

[MIT](LICENSE)

### AI.Client component

The AI.Assist.Cli tool package carries the server, component.json and four read-only C# playbooks
together under each tools/<framework>/any directory. The build stamps the package version into
the manifest. Each SKILL.md contains its own 24 by 24 SVG path. The component icon uses the same
format. No external icon files or downloads are required.

Edit src/AI.Assist.Cli/Component to change the shipped catalog. Keep the component GUID stable.
The manifest lists skill directory names. Each must match the skill name and use a lowercase slug.
The client validates the executable and controls project grants. The component test compares the
union of declared MCP tools with the running server's tools/list response.

## MCP Bundles

From the repository root, use PowerShell 7.4+, the .NET 11 SDK and the .NET 8 runtime for the local CLI.
Use a fresh output directory for each publish.

```powershell
dotnet tool restore
dotnet publish src/AI.Assist.Cli -f net11.0 -c Release -p:Version=1.0.0-beta07 -p:CreateMcpBundle=true -p:UseAppHost=false -o .packages/mcpb07
```

The pinned mcpb.cli discovers the published server against an empty temporary directory.
It writes Windows static responses into the published manifest. The build checks identity and tool names,
compacts the manifest for AI.Client and packs it again without starting a second server.
Only bundle builds require this tool. Ordinary NuGet packing and client installations remain independent.
Run `./.github/scripts/Test-McpBundle.ps1 -Version 1.0.0-beta07` for the CI check with Node.js and npx.
It unpacks the artifact, compares manifest hashes and runs both validators.
The unsigned framework-dependent bundle requires dotnet on PATH and a compatible SDK.
Select a trusted directory. MSBuild may execute project code even though the stdio configuration disables file edits.
AI.Client uses component.json for its own project grants and playbooks. Other hosts can use manifest.json independently.
