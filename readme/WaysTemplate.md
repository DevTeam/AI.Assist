## The four ways to use it

One extractor writes the map. Four things run it or answer questions from it: a task of your own
build, a source generator of the compiler, the `ai-assist` command, and an MCP server that answers
from a compilation. They write the same bytes, so a project may use any of them, and only one of them
has to be available.

| Way | What you install | When it runs | What it gives you |
|---|---|---|---|
| [MSBuild task](#way-1-the-msbuild-task) | `AI.Assist` package | your build, including CI | `obj/ai/` after every build, in every editor |
| [Source generator](#way-2-the-source-generator) | the same package | the design-time compilation of an IDE | `obj/ai/` that follows typing, before a save |
| [`ai-assist` command](#way-3-the-ai-assist-command) | `AI.Assist.Cli` tool | on demand, or `watch` after a save | the `.ai/` snapshot, the agent guidance, a freshness check |
| [MCP server](#way-4-the-mcp-server) | the same tool | a question of a client | answers from a compilation, not only from the last build |

Every section below has the same shape — a summary table, why it exists, when to use it, how to set it
up, what you gain, what it costs — so two ways can be compared paragraph by paragraph.

### How they fit together

- `obj/ai/` is build output and is never committed. `.ai/` is a snapshot, and only `publish` writes
  it, so a build never touches a tracked file.
- The package starts two of the four at once: it carries the task and the generator, they share one
  extractor, and each writes a file only when its bytes differ from what is on disk. Two ways running
  side by side therefore cannot disagree, and the slower one costs nothing extra.
- `dotnet ai-assist watch` is a command, but it is the third trigger that keeps `obj/ai/` current: it
  serves an editor that compiles only on demand. It is described with the command because a reader
  meets it as one tool.
- No way depends on another. A compiler that cannot load the generator ignores it and the task writes
  the same map after the build; a project that never installs the tool still gets `obj/ai/`; a
  repository without a build has nothing to publish and `publish` says so.
- What none of them changes: the map holds declarations, paths and edges, never bodies and never
  string literals. A generated file under `obj/` is compiled but not mapped, and a missing entry means
  "not indexed", not "does not exist".

### When the map pays

Turn the map on when the answers you need are references or counts — *where is this declared, who
calls it, what breaks if I change this signature, how is the solution laid out* — and when the
questions come in a series, so the build is paid once for many answers.

Skip it when the answers are meanings. An agent asked what a method does reads the source either way
and only adds a lookup in front of it. A single short question is the other case to think about: in
the measurement below the ten of them took 2.7 calls each against 1.7 for a question of the longer
set, because the lookup and the source read are both paid for one fact.

### Which one to choose

| Your situation | The way |
|---|---|
| an agent and a person work in the same working copy | the source generator, with the task as the guarantee behind it |
| the editor compiles only on demand | `dotnet ai-assist watch` |
| CI, or a teammate who clones the repository and should not have to build it | a committed `.ai/`, written by `publish` |
| CI has to fail when the snapshot no longer matches the sources | `verify` |
| an agent has to be told how to read the map at all | `init` |
| the question is about code that has not been built yet — an unsaved edit, an overload, a use inside a body, a diagnostic | the MCP server, with `session_load` |
| the client is an agent that can call MCP tools and should not have to read files at all | the MCP server |

