## Packages

The repository publishes three packages, and a consumer installs only what it uses:

<!-- ai-assist:packages -->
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

