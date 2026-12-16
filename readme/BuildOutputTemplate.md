## What a build produces

| Path | Written by | Role |
|---|---|---|
| `obj/ai/<Project>/symbols.ndjson` | build | one declaration per line, ordered by documentation id |
| `obj/ai/<Project>/files.ndjson` | build | one card per file: sha256, size, lines, public symbols, summary |
| `obj/ai/<Project>/manifest.json` | build | the fingerprint of the inputs that produced the map |
| `obj/ai/<Project>/di.ndjson` | a container generator | the compositions it reported, copied here from the build |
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

What `MAP.md` holds, in this order: the projects with their role and counters, the public types of
each project grouped by directory with their documentation, and — when a container generator
reported one — the root and edge listing of its compositions. A test project gets a one-line card
per file instead of its types. The document is cut at `--budget` characters (15000 by default) on a
line boundary and says that it was cut; the full list stays in `.ai/symbols/`.

