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

