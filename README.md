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

The map holds declarations, not bodies: an entry says where a member is, what its comment says it
does and what it touches, so the reader opens exactly one file at exactly one line.

An XML comment is not copied into the map as markup. Its summary, parameters, result, exceptions and
remarks become one description, `<inheritdoc/>` is resolved to the member it inherits from, and a
`<see cref="..."/>` becomes an edge to the declaration it names — a link, not prose a model has to
resolve by search.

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

## Packages

The repository publishes three packages, and a consumer installs only what it uses:

| Package | Targets | Install | What it is |
|---|---|---|---|
| `AI.Assist` | `netstandard2.0` | `dotnet add package AI.Assist` | Compile-time code map for AI agents: signatures, spans, file cards and dependency edges in a stable NDJSON format. Add this package to a project to write its code map into obj/ai/ after a build, then publish the snapshot with the ai-assist tool. |
| `AI.Assist.Cli` | `net11.0` | `dotnet tool install -g AI.Assist.Cli` | Command line of AI.Assist: install the agent guidance, publish the code map snapshot and verify that it is fresh. |
| `AI.Assist.Abstractions` | `netstandard2.0` | `dotnet add package AI.Assist.Abstractions` | The format of the code map of AI.Assist: entries, schema names, NDJSON, hashing and paths. Reference it to write map files, including the facts a container generator reports. |

A project that adds `AI.Assist` gets the map from its own build: the package carries the MSBuild
task, its targets and the source generator, and it has no `lib/` on purpose, so it adds no reference
to the compiled code of a consumer. That is why the two libraries next to it, `AI.Assist.Core` and
`AI.Assist.Tasks`, are never installed on their own: each travels inside the package that needs it.

`AI.Assist.Abstractions` is the exception and the only package of the three that is a library a
consumer references. It owns the format — entries, schema names, NDJSON, hashing, paths — so a tool
outside this repository writes the same files and reads them back with the same code. Version it
with care: a change of a field is a change of the format.

`AI.Assist.Cli` is the `ai-assist` tool. It is the only thing that has to be installed to use the
command, and it carries the MCP server of the `mcp` command inside its assembly, so no second tool is
needed for an editor or an agent that asks the repository over the protocol.

The packages come from `build pack`, which writes them to `.packages/`; the section below says how
they reach a feed.

The two libraries that are not in the table, `AI.Assist.Core` and `AI.Assist.Mcp`, add nothing to a
consumer's project. A new package is a name in `Directory.Build.props`, a project of `src/` and one
entry in the pack step, and this table follows them all.
## What a build produces

| Path | Written by | Role |
|---|---|---|
| `obj/ai/<Project>/symbols.ndjson` | build | one declaration per line, ordered by documentation id |
| `obj/ai/<Project>/files.ndjson` | build | one card per file: sha256, size, lines, public symbols, summary |
| `obj/ai/<Project>/manifest.json` | build | the fingerprint of the inputs that produced the map |
| `obj/ai/<Project>/di.ndjson` | a container generator | the compositions it reported, copied here from the build |

A project built for several frameworks writes one directory per framework below `<Project>`, and
`publish` writes one symbol file per framework: each framework compiles its own set of declarations.
| `.ai/MAP.md` | `publish` | the short overview an agent reads first (bounded budget) |
| `.ai/symbols/<Project>.ndjson` | `publish` | one file per project, the whole set of declarations |
| `.ai/files.ndjson` | `publish` | the cards of every project in one file |
| `.ai/di/<Project>.ndjson` | `publish` | the same facts, published with the snapshot |
| `.ai/MANIFEST.json` | `publish` | schema version, generator version, revision, fingerprints, counters |
| `.ai/AGENTS.block.md` | `publish` | the instruction block, for a repository that reads it from the snapshot |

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

## Use it

The tool is a .NET tool with the command `ai-assist`. Its commands show what a build left in
`obj/ai/` and turn it into the snapshot of `.ai/`:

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

`mcp` serves the repository to a Model Context Protocol client over the standard streams of the
process, until its input closes. The standard output of that command carries protocol messages and
nothing else: every diagnostic goes to the standard error stream. The server reports at which level it
can answer: `map` means it reads the files a build wrote into `obj/ai/` or the snapshot in `.ai/`, so its
answers describe the code of the last build and not an unsaved buffer. It starts no compiler and no
project evaluation for a status query, and it writes no file of the repository unless the command was
started with `--allow-writes`.

| Tool | What it answers |
|---|---|
| `apply_change` | Apply a previewed change |
| `diagnostics` | Diagnostics |
| `find_references` | Find references |
| `find_symbol` | Find symbols |
| `format_preview` | Preview a format |
| `get_symbol` | Describe a declaration |
| `impact` | Impact of a change |
| `outline` | Outline of a file |
| `rename_preview` | Preview a rename |
| `session_load` | Load a compilation |
| `session_status` | Session status |
| `sessions_list` | List sessions |
| `symbol_at` | Declaration at a position |
| `type_hierarchy` | Type hierarchy |

Each answer of a session carries the level it came from, the reason a higher one was not reached, the
generation of the session and whether a source file changed after the code was compiled. Declarations
are named by the documentation id the map uses, with the same signature and the same span, so an answer
of a session and a line of `symbols.ndjson` can be compared without translating one into the other. A
list answer is paginated by a cursor that names the last record received, and a session that cannot
answer a question says so instead of returning an empty list. A list is bounded twice: by the number
of records it was asked for and by `--budget`, the characters of its text, and `cutBy` says which of
the two stopped it, so a caller sees that a larger limit would not help and continues by the cursor.

Writing is off unless the command was started with `--allow-writes`. A session that writes previews a
change as an exact list of ranges, and applies it only if every file is unchanged since the preview and
every range still holds the text the plan predicted; otherwise it writes nothing at all. Applying a plan
returns `undoPlanId`, which puts every touched file back as it was; the undo is a plan like any other,
so it is applied by the same `apply_change` and refuses a file that changed after the write. A write
compiles the projects that hold the file again, and the projects that depend on them, so an answer after
it describes the new code.

The map itself needs no tool at all: installing the package is enough for a build, and a repository
that builds from sources imports `src/AI.Assist.Tasks/build/AI.Assist.targets` and gets the same
result.

The repository root is the nearest directory up from `--root` that has a `.git` or a solution
(`*.slnx`, then `*.sln`); a directory with neither is used as is, so the tool also works in a folder
that is not a repository. A revision is `git rev-parse HEAD`, plus `-dirty` when the work tree has
changes, and `nogit` when git is absent or the directory is not its repository.

Exit codes: `0` for success; `1` for a stale or missing snapshot, for `publish` without a work
directory, and for an `init` conflict; `2` for a usage error; `3` when the guidance is not embedded in
the build.

## Properties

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

Compositions: 1 · Roots: 7 · Bindings: 8 · Edges: 13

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

## When to use it

Turn the map on when the answers you need are references or counts — *where is this declared, who
calls it, what breaks if I change this signature, how is the solution laid out* — and when the
questions come in a series, so the build is paid once for many answers.

Skip it when the answers are meanings. An agent asked what a method does reads the source either way
and only adds a lookup in front of it. A single short question is the other case to think about: in
this series the ten of them took 2.7 calls each against 1.7 for a question of the longer set, because
the lookup and the source read are both paid for one fact.

Two limits: the numbers come from one library, one model and 67 questions, so the direction of the
difference is solid and the percentages are not; and the solution had no container, so the
*Facts of a container generator* section — which implementation serves a contract, with which
lifetime and tag — was never exercised here and adds to this.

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
src/AI.Assist.Abstractions   the format: entries, schema names, NDJSON, hashing, paths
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
dependencies of the task: the package puts it in `analyzers/dotnet/cs/` next to `AI.Assist.Core.dll`
and `AI.Assist.Abstractions.dll`, which are its only dependencies at compile time. Its Roslyn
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
dotnet run --project ./build -- watch     # Keep obj/ai current while you edit
```

`AI_ASSIST_VERSION` stamps a version into the packages and into the generator version of the map.

**Check** (`main.yml`) runs on every push to `master` and on every pull request: build of the
solution, tests, the sample consumer, the packages, and a validation of their identity and contents,
kept as the `nuget-packages` artifact.

**Release** (`packages.yml`) runs on a version tag such as `1.0.0` or `1.0.0-preview.1` — canonical
SemVer, no `v` prefix — or manually by **Actions → Release → Run workflow** with the version in
`tag`; a manual run without that tag builds the selected branch and cannot publish. The workflow
builds and tests the tagged commit, packs the packages with the tag version, validates their
identity and contents, and keeps them as the `nuget-packages` artifact for 30 days.

Publishing is a separate job and never happens automatically: it runs only when a manual run has
`publish` checked, and only for a version that has a tag. It needs the `NUGET_USER` secret and the
`nuget` environment; existing versions are skipped, so a partial publication is resumed by rerunning
the job. Until a release is asked for, a tag just produces the artifact.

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
