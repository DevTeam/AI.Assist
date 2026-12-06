# Code map format

All paths are relative to the repository root and use forward slashes. All hashes are lowercase
hexadecimal SHA256 over UTF-8 without a byte order mark. Files use `\n` and carry no byte order
mark, so two runs produce the same bytes.

## `.ai/MANIFEST.json`

| Field | Meaning |
|---|---|
| `schemaVersion` | Format version. A reader refuses a major version it does not know. |
| `generatorVersion` | Version of the tool that produced the map. |
| `revision` | `git rev-parse HEAD` plus `-dirty` when the work tree had changes. |
| `fingerprint` | Hash of all inputs: sources, references, defines, language version, `.editorconfig` and `Directory.Build.props`. |
| `mapChars`, `mapEntries` | Size of `MAP.md` and the number of declarations it names. |
| `symbolFiles` | Symbol files of the snapshot, in ordinal order. |

## `.ai/symbols/<Project>.ndjson`

One declaration per line.

| Field | Meaning |
|---|---|
| `id` | Documentation comment id (`T:`, `M:`, `P:`, `F:`, `E:`). Stable across a file move. |
| `kind` | `class`, `struct`, `interface`, `record`, `enum`, `delegate`, `method`, `constructor`, `property`, `field`, `event`. |
| `signature` | Qualified display string with modifiers, return type and parameters. |
| `accessibility` | `public`, `internal`, `protected`, `private` and their combinations. |
| `file`, `span` | Source file and 1-based `line:column-line:column`. |
| `project` | Project that declares the symbol. |
| `dependencies` | Ids of declarations of the same solution this one refers to. |
| `usedBy` | Ids that refer to this declaration. Empty in test projects. |
| `documentation` | First sentence of the XML summary, markup removed. |
| `isObsolete` | The declaration carries `[Obsolete]`. |
| `hash` | SHA256 of the declaration text, so a change is visible without a diff. |

## `.ai/files.ndjson`

| Field | Meaning |
|---|---|
| `path`, `project`, `role` | Location and role: `src`, `test`, `docs`. |
| `sha256`, `bytes`, `lines` | Content identity and size. |
| `publicSymbols` | Number of public and protected declarations in the file. |
| `summary` | Summary of the main type of the file. |
| `head` | First line that carries code, for a quick recognition. |
