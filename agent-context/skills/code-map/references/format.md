# Code map format

All paths are relative to the repository root and use forward slashes. All hashes are lowercase
hexadecimal SHA256 over UTF-8 without a byte order mark. Files use `\n` and carry no byte order
mark, so two runs produce the same bytes.

## `.ai/MANIFEST.json`

| Field | Meaning |
|---|---|
| `schemaVersion` | Format version. A reader refuses a major version it does not know. Version 2 added `spans` and made one line stand for one declaration instead of one file; version 3 made the target framework a part of the identity of a project, so a project built for several frameworks has one map per framework. |
| `generatorVersion` | Version of the tool that produced the map. |
| `revision` | `git rev-parse HEAD` plus `-dirty` when the work tree had changes. |
| `fingerprint` | Hash of all inputs: sources, references, defines, language version, `.editorconfig` and `Directory.Build.props`. |
| `mapChars`, `mapEntries` | Size of `MAP.md` in characters of rendered Markdown, and how many declarations its listing names. `MapChars` is a count of characters, not of the bytes of the file: Markdown of this map carries `—` and `·`, which take more than one byte in UTF-8. |
| `symbolFiles` | Symbol files of the snapshot, in ordinal order. |
| `diFiles` | Facts files of the snapshot, in ordinal order. |

A project entry additionally carries `di`, the fingerprint of the facts the generator reported, and
`diEntries`, their count; `verify` refuses a snapshot whose fingerprints no longer match the work
directories of the last build. It also carries `framework`: the target framework the map describes,
empty when the project names one framework. A project built for several frameworks appears once per
framework, and each of them has its own symbol file.

## `.ai/symbols/<Project>.<framework>.ndjson`

One file per compilation: `<Project>.ndjson` when the project names one framework, and
`<Project>.<framework>.ndjson` when it is built for several. A framework is a part of the identity of
a map because each of them compiles its own set of declarations: a conditional branch, a reference
that only one framework resolves and a member the compiler removes all differ between them. Without
that split every framework wrote the same files and the last build won.

One declaration per line.

| Field | Meaning |
|---|---|
| `id` | Documentation comment id (`T:`, `M:`, `P:`, `F:`, `E:`). Stable across a file move. |
| `kind` | `class`, `struct`, `interface`, `record`, `enum`, `delegate`, `method`, `constructor`, `property`, `field`, `event`. |
| `signature` | Qualified display string with modifiers, return type and parameters. |
| `accessibility` | `public`, `internal`, `protected`, `private` and their combinations. |
| `file`, `span` | Source file and 1-based `line:column-line:column`. A file outside the repository root has no entry at all: its path would name the machine that built the map. |
| `spans` | Every place the declaration is written, in file order. The first is `span`; a type is spread over several files when it is `partial`, and it still has one line. |
| `project` | Project that declares the symbol. |
| `framework` | The target framework the declaration was compiled for; empty when the project names one. |
| `dependencies` | Ids of declarations of the same solution this one refers to, including the ones its XML comment links with `cref`. |
| `usedBy` | Ids that refer to this declaration, collected from the references the declarations of the solution make. It is not exhaustive: a type reached only through the signature of another type may have none. |
| `documentation` | The comment of the declaration as one description: the summary, then the labelled parts a reader would otherwise open the file for. Empty when the declaration is undocumented. |
| `isObsolete` | The declaration carries `[Obsolete]`. |
| `hash` | SHA256 of the declaration text, so a change is visible without a diff. |

### `documentation`

A declaration that only carries a `<summary>` stores exactly that sentence. Every other part is
appended with a label, so a model reads the meaning of a member without the XML that documents it:

```text
Formats an order. Params: order — The order to print. Returns: The text of the order. Throws: ArgumentNullException — When order is null.
```

| Part | Label |
|---|---|
| `<param>` | `Params: name — text`, several joined by `;` |
| `<typeparam>` | `Type params: name — text` |
| `<returns>` | `Returns: text` |
| `<value>` | `Value: text` |
| `<exception>` | `Throws: Type — text` |
| `<remarks>` | `Remarks: text` |
| `<example>` | `Example: text` |

Whitespace is collapsed, entities are decoded, `<see cref="..."/>` shows the simple name of the
declaration it names and `<paramref>`/`<typeparamref>` show the parameter. `<inheritdoc/>` is resolved
to the overridden or implemented member before the text is taken, so the field never says
`inheritdoc`. A description is cut at 500 characters and a cut one ends with `...`.

## `.ai/di/<Project>.ndjson`

The facts a compile-time container generator reported about its compositions. The map does not derive
them: they are the generator's own statement, so a reader never checks a record against a
declaration. One JSON object per line, lower camel case fields, ordered by kind and composition with
the ordinal comparer; the first line is `meta`.

| Kind | Fields | Meaning |
|---|---|---|
| `meta` | `schema`, `generator`, `generatorVersion`, `assembly`, `fingerprint`, `setups` | what wrote the file and how a copy can be compared with it |
| `setup` | `composition` | one composition of the project |
| `root` | `composition`, `name`, `type`, `isPublic`, `args` | an entry point; `args` is the number of arguments of a root method |
| `binding` | `composition`, `id`, `contracts`, `tag`, `lifetime`, `implementation`, `source` | what the container returns for a contract |
| `edge` | `composition`, `consumer`, `injection`, `tag`, `dependency`, `position` | which consumer needs which dependency |
| `diagnostic` | `composition`, `id`, `message` | a generator diagnostic, identified by `id` rather than by its localized text |

A reader accepts the file only when `schema` is the version it knows and `assembly` names the
assembly of the project; anything else is refused with a reason and reported as a diagnostic of the
map. A missing file is a normal state: the project simply uses no such generator. The `fingerprint`
is the SHA256 of the record lines without the `meta` line, so it cannot cover itself; a snapshot
stores it and `verify` compares the two.

## `.ai/files.ndjson`

| Field | Meaning |
|---|---|
| `path`, `project`, `role` | Location and role: `src`, `test`, `docs`. |
| `sha256`, `bytes`, `lines` | Content identity and size. |
| `publicSymbols` | Number of public and protected declarations in the file. |
| `summary` | Summary of the documented public type of the file, so a card says what the file is for. |
| `head` | First line that carries code, for a quick recognition. |
