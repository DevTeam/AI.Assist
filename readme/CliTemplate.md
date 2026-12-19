## Way 3: the `ai-assist` command

| | |
|---|---|
| What it is | the `AI.Assist.Cli` .NET tool, command `ai-assist` |
| Runs when | you run it: once per release, in CI, or as `watch` while you edit |
| Produces | `.ai/` (a snapshot), the agent guidance of `init`, and `obj/ai/` in the case of `watch` |
| Needs | `dotnet tool install -g AI.Assist.Cli`; the map of a build for everything but `watch` |
| Cost | one process start, milliseconds for a status query; a design-time build per changed project for `watch` |

### Why it exists

Two things a build cannot do. It cannot write a tracked snapshot — a build that edits a file under
version control is a build nobody trusts — and it cannot decide that an agent should be told how to
read the map. Both are decisions of a person at a moment of their choosing, so both are commands.

### When to use it

- **`init`** — once per repository, to put the reading protocol where an agent looks for it: a marked
  block in `AGENTS.md` and `CLAUDE.md`, the `code-map` skill and a manifest of what the tool owns.
- **`publish`** — when a `.ai/` snapshot has to exist for an agent, a teammate or CI, built from the
  last build.
- **`verify`** — as a CI gate that fails when `.ai/` no longer matches the sources.
- **`status`** — to see which work directories exist, what they hold and whether the snapshot is
  fresh.
- **`watch`** — for an editor that compiles only on demand, so `obj/ai/` still follows a save.
- **`remove`** — to take the guidance back out, keeping every file you edited.
- **`mcp`** — to serve the repository to an MCP client: [the next way](#way-4-the-mcp-server).

### How to set it up

```bash
dotnet tool install -g AI.Assist.Cli
dotnet ai-assist init      # once: AGENTS.md, CLAUDE.md, the skill, .ai-assist.json
dotnet build               # the map, written by the task of the package
dotnet ai-assist publish   # .ai/, for the repository
```

The full set of commands, and the options that apply to all of them:

<!-- ai-assist:commands -->
Options: `--root <directory>` starts from another directory instead of the current one;
`--budget <characters>` sets the upper bound of `MAP.md` (at least 1000, 15000 by default), and of one
answer of `mcp` (at least 1000, 12000 by default);
`--dry-run` makes `init` and `remove` report what they would do and write nothing; `--verbose` makes
`watch` also report the projects that were already up to date.

`init` writes one marked block into `AGENTS.md` and into `CLAUDE.md`, the `code-map` skill and its
references into `.agents/skills/` and `.claude/skills/`, and an ownership manifest `.ai-assist.json`.
It is idempotent, and a file it does not own is reported as a conflict and left untouched; `remove`
takes back only the files whose content is still the one it wrote.

The repository root is the nearest directory up from `--root` that has a `.git` or a solution
(`*.slnx`, then `*.sln`); a directory with neither is used as is, so the tool also works in a folder
that is not a repository. A revision is `git rev-parse HEAD`, plus `-dirty` when the work tree has
changes, and `nogit` when git is absent or the directory is not its repository.

Exit codes: `0` for success; `1` for a stale or missing snapshot, for `publish` without a work
directory, and for an `init` conflict; `2` for a usage error; `3` when the guidance is not embedded in
the build.

`watch` runs the same design-time build an IDE runs
(`dotnet msbuild <project> -t:Compile -p:DesignTimeBuild=true`
`-p:BuildingInsideVisualStudio=true -p:SkipCompilerExecution=true -p:ProvideCommandLineArgs=true`),
once per project and at most once per 500 ms of quiet, and skips `obj`, `bin`, `artifacts`,
`node_modules`, `.git`, `.vs` and `.idea`. A change to `.editorconfig`, `.globalconfig`,
`Directory.Build.props` or `.targets`, `global.json`, or any `.csproj` in the tree rebuilds every
project it can affect. `Ctrl+C` stops it. It prints what changed and stays silent about projects that
were already current unless `--verbose` is given.

### What you gain

- **A snapshot an agent can read without a build.** `.ai/MAP.md` is the short overview, `.ai/symbols/`
  the full set of declarations, `.ai/files.ndjson` the cards, and `.ai/MANIFEST.json` the schema
  version, the revision and the fingerprint each file was built from.
- **A freshness you can check.** `verify` exits with `1` when the snapshot was built from another
  revision, another fingerprint, another schema version or other facts — so no agent reads a map of
  code that has already changed.
- **Guidance that is installed, not described.** `init` puts the reading protocol where an agent looks
  for it, and the round trip is honest: a file the tool does not own is a conflict, and `remove` takes
  back only files whose content is still the one it wrote.
- **A budget.** `--budget` bounds `MAP.md` (15000 characters by default), so the first file an agent
  opens cannot flood a context, and the full list stays in `.ai/symbols/`.
- **`watch`** keeps `obj/ai/` current for an editor that compiles only on demand, and says which
  project it refreshed.

### What it costs

- **A second thing to install** beside the package. It is the same command for a person, a script and
  CI, so one tool covers setup, publishing and checking.
- **`publish` is a decision, not a side effect.** `.ai/` is only as fresh as the last run, and
  `AI_AssistPublishOnBuild` exists for a repository that would rather have the build refresh it.
- **A snapshot in a commit.** `.ai/` is tracked on purpose, so its diff is a diff of the map: for a
  large solution that is a real amount of text, and `verify` in CI is what keeps it worth reading.
- **`watch` costs a design-time build per changed project**, so it suits the editor that needs it and
  is unnecessary where the generator already runs.

