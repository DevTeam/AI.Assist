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

## What a build produces

| Path | Role |
|---|---|
| `obj/ai/<Project>/symbols.ndjson` | one declaration per line, ordered by documentation id |
| `obj/ai/<Project>/files.ndjson` | one card per file: sha256, size, lines, public symbols, summary |
| `obj/ai/<Project>/manifest.json` | the fingerprint of the inputs that produced the map |
| `obj/ai/<Project>/di.ndjson` | the compositions a container generator reported, copied here from the build |
| `.ai/MAP.md` | the short overview an agent reads first (bounded budget) |
| `.ai/symbols/<Project>.ndjson`, `.ai/files.ndjson` | the snapshot for the repository, published on purpose |
| `.ai/di/<Project>.ndjson` | the same facts, published with the snapshot |
| `.ai/MANIFEST.json` | schema version, generator version, revision, fingerprint, counters |

`obj/ai/` is build output and never committed. `.ai/` is a snapshot that a person publishes, so a
build never touches tracked files.

## Facts of a container generator

A compile-time container knows the object graph exactly, so it can report it instead of leaving an
agent to read generated code. AI.Assist owns the format of that report, and a container package
writes it: with Pure.DI it is the `Hint.AiAssist` setup hint.

```c#
DI.Setup("Composition")
    .Hint(Hint.AiAssist, "On")
    .Bind<IService>().To<Service>()
    .Root<IService>("Root");
```

The generator writes `di.ndjson` to `$(AI_AssistFactsPath)`, which the build publishes and passes to
the compiler as `build_property.ai_assistfactspath`; the property is set whenever the map is on,
whether or not the project uses the generator of this package. The generator does not reference
AI.Assist and does not need it installed: without the property it falls back to `obj/ai/<Project>`.

The map reads the file as the generator's own statement and never re-derives it from Roslyn. A file
of another `schema`, `generator` or `assembly` is refused with a reason and reported as a diagnostic
of the map; a missing file is a normal state. `publish` copies the facts into `.ai/di/` together
with their fingerprint, and `verify` reports a snapshot whose fingerprints no longer match the work
directories of the last build. The record reference is in
[the format](agent-context/skills/code-map/references/format.md).

## Use it

```bash
dotnet build                     # writes obj/ai/, also during the design-time builds of an IDE
dotnet ai-assist init            # once: AGENTS.md block, CLAUDE.md pointer, code-map skill
dotnet ai-assist publish         # .ai/ from the work directories of the last build
dotnet ai-assist verify          # exit code 1 when .ai/ no longer matches the sources
dotnet ai-assist status          # what the last build wrote and whether the snapshot is fresh
dotnet ai-assist watch           # keep obj/ai/ current while editing, without a full build
dotnet ai-assist remove          # remove what init installed, keeping hand-edited files
```

The tool is a .NET tool with the command `ai-assist`, and the same work is available as an MSBuild
task: importing `build/AI.Assist.targets` is enough for `dotnet build`.

## While a person works in an IDE

The map is written twice, by two paths that share one extractor and produce the same bytes:

- a **source generator**, shipped as an analyzer, runs on the design-time compilation an IDE performs
  as you type, so `obj/ai/` follows an edit before anything is saved or built;
- an **MSBuild task** runs after `CoreCompile`, so a `dotnet build`, a CI run and an editor that does
  not run analyzers in design time all still get the map.

Nothing is parsed when the inputs are unchanged: both paths compare a fingerprint of the sources, the
references, the project file and the configuration files, and write nothing when they match. Idle
typing costs one hash, not one compilation. The generator indexes the text of the compilation, not the
file on disk, so the map of an unsaved buffer describes the code in front of the person.

The MSBuild target is deliberately not incremental: MSBuild treats a removed source as a missing input
rather than a stale output, so an incremental target would keep the card of a file that no longer
exists. The task decides by itself, and the fingerprint covers a file that disappeared, a new
`.editorconfig` in a subdirectory and a changed `.globalconfig`.

A compiler that cannot load the generator — an older Roslyn, a duplicate copy of the assembly — ignores
it, and the task after the build writes the same map, so the map never depends on the generator being
present. An editor that compiles only on demand can also use `dotnet ai-assist watch`, which runs the
same design-time compilation after a save, a delete, a rename and after a change to a project or
configuration file anywhere in the tree.

## Properties

| Property | Default | Meaning |
|---|---|---|
| `AI_AssistEnabled` | `true` | turns the map off for one project |
| `AI_AssistProjectRole` | `src` | `src`, `test`, `docs`; a test project gets compact cards |
| `AI_AssistWorkDirectory` | `obj/ai/<Project>` | where the map of this project lands |
| `AI_AssistFactsPath` | `$(AI_AssistWorkDirectory)/di.ndjson` | where a container generator writes the facts of its compositions; also visible to every analyzer as `build_property.ai_assistfactspath`, set whenever the map is on |
| `AI_AssistPublishOnBuild` | `false` | also refresh `.ai/` after a build |
| `AI_AssistContinueOnError` | `true` | a broken map never breaks the build |
| `AI_AssistRevision` | | value stored in `revision`, normally set by CI |

## Determinism

Paths are relative to the repository root with forward slashes, records are sorted with
`StringComparer.Ordinal`, files are UTF-8 without a byte order mark and use `\n`. The map contains no
absolute paths, no dates, no machine names, no method bodies and no string literals, so two people
building one commit get the same bytes.

A stale map is worse than a missing one, so every artifact carries the fingerprint of its inputs:
`verify` refuses a snapshot that no longer matches, and the task rebuilds a map written by another
generator version instead of trusting it.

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
docs                         the icon of the project
samples                      a consumer of the tool, built by samples/Sample.slnx
tests                        tests of the extraction, the format, the generator and the installer
```

The generator is a separate assembly from the task, so the compiler loads it without the MSBuild
dependencies of the task: the package puts it in `analyzers/dotnet/cs/` next to `AI.Assist.Core.dll`
and `AI.Assist.Abstractions.dll`, which are its only dependencies at compile time.

The samples are not a part of `AI.Assist.slnx`: they load the task assembly from this repository's
build output, and a solution build would rewrite that file while a sample build holds it.

## Build and packages

The build of this repository is a .NET console application, so a local step and a CI step are the
same command:

```bash
dotnet run --project ./build -- compile   # build the solution (Release)
dotnet run --project ./build -- test      # test the built solution
dotnet run --project ./build -- sample    # build the sample consumer and check its map
dotnet run --project ./build -- pack      # create the packages in .packages/
```

`AI_ASSIST_VERSION` stamps a version into the packages and into the generator version of the map.

**Check** (`main.yml`) runs on every push to `master` and on every pull request: restore, build,
tests, the sample consumer and the packages as artifacts.

**Release** (`packages.yml`) runs on a version tag such as `1.0.0` or `1.0.0-preview.1` — canonical
SemVer, no `v` prefix — or manually by **Actions → Release → Run workflow** with the version in
`tag`; a manual run without that tag builds the selected branch and cannot publish. The workflow
builds and tests the tagged commit, packs the two packages with the tag version, validates their
identity and contents, and keeps them as the `nuget-packages` artifact for 30 days.

Publishing is a separate job and never happens automatically: it runs only when a manual run has
`publish` checked, and only for a version that has a tag. It needs the `NUGET_API_KEY` repository
secret; existing versions are skipped, so a partial publication is resumed by rerunning the job. Until
the secret is configured and a release is asked for, a tag just produces the `nuget-packages`
artifact.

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
