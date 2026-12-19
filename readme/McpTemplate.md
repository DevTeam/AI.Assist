## Way 4: the MCP server

| | |
|---|---|
| What it is | the `mcp` command of the same tool: a Model Context Protocol server over stdin and stdout |
| Runs when | a client asks; it compiles nothing until a tool asks it to |
| Produces | answers from `obj/ai/` and `.ai/` at first, and from a compilation after `session_load` |
| Needs | `AI.Assist.Cli`, and a client that can start an MCP server |
| Cost | no compiler for a status query; seconds per project for `session_load`; writes only with a directory declared writable |

### Why it exists

The map describes the code of the last build. Some questions are about the code as it is now — an
overload the compiler resolved, a use inside a method body, a diagnostic, a rename preview — and no
file on disk can answer them. The server closes that gap without a second idea of what a declaration
is: an answer of a session is named by the same documentation id, carries the same signature and the
same span as a line of `symbols.ndjson`, so the two can be compared without translating one into the
other.

### When to use it

- The client can call MCP tools, and the question is about the code as it is now rather than about the
  last build: an unsaved edit, a use inside a body, `diagnostics`, `impact`, `rename_preview`.
- The answer has to be a preview of a change with exact ranges, applied only if every file is
  unchanged since the preview.
- A single session should serve several repositories, each with its own right to be read or changed.

The protocol itself owns the standard output of the process, so every diagnostic goes to the standard
error stream and nothing else may be printed there.

### How to set it up

Register the command in the MCP settings of the client:

```bash
dotnet ai-assist mcp                     # the repository of the current directory
dotnet ai-assist mcp --root C:\src\A --writable-root C:\src\B --max-sessions 8 --budget 20000
```

- `--root <directory>` declares one directory to serve read-only; repeat it for several. Without any
  `--root` the server serves the repository of the current directory, which is what a client that
  predates sessions gets.
- `--writable-root <directory>` declares one a tool may change. `--allow-writes` makes a single
  `--root` writable and is refused beside several, because it does not say which of them it is about.
- `--max-sessions <count>` is how many sessions stay open at once, 32 by default; past that number the
  least recently used one is dropped and compiled again on its next call.
- `--no-map-fallback` refuses a question the loaded compilations cannot answer instead of answering
  it from the map of the last build. Such an answer carries `tier: refused` and a reason naming the
  flag, so a caller can tell a refusal from an empty result.
- `--budget <characters>` bounds the text of one answer, 12000 by default.

Each directory becomes a session named after its repository, and `sessions_list` reports the ids to
pass as `session`; omit `session` when the server serves one directory. A session that was not
declared is refused with the list of the ones that were, because the right to read and write a
directory belongs to the person who started the command.

### The tools it publishes

Every tool takes a `session` when the server serves several directories.

<!-- ai-assist:tools -->
### What you gain

- **Answers from the code as it is.** `tier` says where an answer came from — `map` (the files of the
  last build) or `compilation` — and `reason` says why a higher tier was not reached, naming
  `session_load` when that is what the caller is missing. `stale` is `true` when a source changed
  after the compilation was built, and `generation` goes up with every load, so two answers of the
  same generation describe the same code.
- **A cheap start.** `initialize`, `tools/list` and `session_status` read files only: the server starts
  in milliseconds and the expensive call is the one the caller chooses.
- **Previews instead of writes.** A change is previewed as an exact list of ranges and applied only if
  every file is unchanged since the preview and every range still holds the text the plan predicted;
  otherwise nothing is written at all. An applied plan returns `undoPlanId`, and the undo is a plan
  like any other, so it refuses a file that changed after the write.
- **A bounded answer.** A list is cut twice — by the record limit asked for and by `--budget` — and
  `cutBy` says which of the two stopped it, so a caller sees that a larger limit would not help and
  continues by the cursor. A cursor names a record and not an offset, so a continued answer neither
  repeats nor skips one.
- **Honest gaps.** A declaration outside the loaded projects is answered from the map with a reason
  rather than reported as unused, and `diagnostics` runs the compiler alone, so a clean answer is not
  a project without analyzer warnings.

### What it costs

- **A client that speaks MCP.** Without one, the files of `.ai/` and the commands of the tool cover
  the same questions about the last build.
- **`session_load` takes seconds per project.** Load the one project the question is about, not the
  solution, and call `session_status` first.
- **Only the projects it loaded are covered.** `impact` and `find_references` describe those and their
  textual uses, and they say so in `reason`; a use found by reflection is not there.
- **Writes need a decision on the command line.** Neither a setting nor a message of the client can
  grant it: only `--writable-root`, or `--allow-writes` for a single root.

