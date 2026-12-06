# AI.Assist

Compile-time code map for AI agents and for the people who work next to them. A build writes a map
of the code — signatures, locations, dependencies, file cards — and an agent reads that map instead
of listing folders and loading whole files.

The map holds declarations, not bodies: an entry says where a member is and what it touches, so the
reader opens exactly one file at exactly one line.

## What a build produces

| Path | Role |
|---|---|
| `obj/ai/<Project>/symbols.ndjson` | one declaration per line, ordered by documentation id |
| `obj/ai/<Project>/files.ndjson` | one card per file: sha256, size, lines, public symbols, summary |
| `obj/ai/<Project>/manifest.json` | the fingerprint of the inputs that produced the map |
| `.ai/MAP.md` | the short overview an agent reads first (bounded budget) |
| `.ai/symbols/<Project>.ndjson`, `.ai/files.ndjson` | the snapshot for the repository, published on purpose |
| `.ai/MANIFEST.json` | schema version, generator version, revision, fingerprint, counters |

`obj/ai/` is build output and never committed. `.ai/` is a snapshot that a person publishes, so a
build never touches tracked files.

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

The task runs after `CoreCompile` and after the design-time compilation an IDE performs as you edit,
so the map follows the code without a separate command. Nothing is parsed when the inputs are
unchanged: the task compares a fingerprint of the sources, the project file and the configuration
files, and writes nothing when they match. Idle typing costs one hash, not one compilation.

An editor that compiles only on demand can be paired with `dotnet ai-assist watch`, which runs the
same design-time compilation after a save.

## Properties

| Property | Default | Meaning |
|---|---|---|
| `AI_AssistEnabled` | `true` | turns the map off for one project |
| `AI_AssistProjectRole` | `src` | `src`, `test`, `docs`; a test project gets compact cards |
| `AI_AssistWorkDirectory` | `obj/ai/<Project>` | where the map of this project lands |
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
src/AI.Assist.Tasks          the MSBuild task and build/AI.Assist.targets
src/AI.Assist.Cli            the ai-assist tool
src/AI.Assist                the package that adds the targets to a project
src/AI.Assist.Toolbox        task helpers for a repository build
agent-context                the files installed into a consumer repository
build                        console build of this repository, composed with Pure.DI
samples                      a consumer of the tool, built by samples/Sample.slnx
tests                        tests of the extraction, the format and the installer
```

The samples are not a part of `AI.Assist.slnx`: they load the task assembly from this repository's
build output, and a solution build would rewrite that file while a sample build holds it.
