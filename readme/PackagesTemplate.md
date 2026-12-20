## Packages

The repository publishes four packages, and a consumer installs only what it uses:

<!-- ai-assist:packages -->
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

