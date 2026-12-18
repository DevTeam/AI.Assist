# Working with a stale or missing map

## The map is stale

`revision` in `.ai/MANIFEST.json` differs from `git rev-parse HEAD`, or `fingerprint` no longer
matches the sources. The map may still be useful for orientation, but every claim taken from it
must be checked in the sources before it is relied on.

Regenerate with `dotnet build` (writes `obj/ai/`) followed by `dotnet ai-assist publish`.

When a question has to be answered before that, and the repository gives an MCP client the command
`dotnet ai-assist mcp`, ask a session instead of the snapshot: `session_status` reports which tier it
can answer at, `session_load` compiles one project and raises that tier to `compilation`, and
`get_symbol`, `find_references` and `symbol_at` then read the code as it is now. An answer says its
`tier` and, through `stale`, whether a source file moved on after it was compiled. Nothing of the map
is replaced by that: a session compiles only the projects it is asked about.

`revision` is `nogit` only when the repository has no Git at all: a linked worktree and a submodule,
whose `.git` is a file, report their commit like any other checkout. When it is `nogit`, `verify`
cannot compare commits and the `fingerprint` of `obj/ai/<Project>/manifest.json` is the only evidence
that the map matches the sources.

## Keeping the map current while you edit

The map is written by the build itself, including the design-time builds an IDE performs while a
person types. When `obj/ai/<Project>/manifest.json` carries the same `fingerprint` as the current
sources, the task writes nothing, so a reader may trust a map whose fingerprint matches.

An editor that compiles only on demand can be paired with `dotnet ai-assist watch`: it watches the
sources and runs the same design-time compilation after a save. The command writes only `obj/ai/`;
the committed `.ai/` changes on `dotnet ai-assist publish`.

## The map is missing

The repository has no `.ai/` directory. Do not create it by hand. Search the sources as usual and,
if the project is meant to have a map, run `dotnet ai-assist init` once and `dotnet ai-assist publish`
after the build.

## The map and the sources disagree

The sources win. Report the disagreement; a wrong map is a defect of the tool, not of the code.
