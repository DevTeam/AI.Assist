## Use it

The tool is a .NET tool with the command `ai-assist`. Its commands show what a build left in
`obj/ai/` and turn it into the snapshot of `.ai/`:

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

`mcp` serves the repository to a Model Context Protocol client over the standard streams of the
process, until its input closes. The standard output of that command carries protocol messages and
nothing else: every diagnostic goes to the standard error stream. The server reports at which level it
can answer: `map` means it reads the files a build wrote into `obj/ai/` or the snapshot in `.ai/`, so its
answers describe the code of the last build and not an unsaved buffer. It starts no compiler and no
project evaluation for a status query, and it writes no file of the repository unless the command was
started with `--allow-writes`.

<!-- ai-assist:tools -->
Each answer of a session carries the level it came from, the reason a higher one was not reached, the
generation of the session and whether a source file changed after the code was compiled. Declarations
are named by the documentation id the map uses, with the same signature and the same span, so an answer
of a session and a line of `symbols.ndjson` can be compared without translating one into the other. A
list answer is paginated by a cursor that names the last record received, and a session that cannot
answer a question says so instead of returning an empty list. A list is bounded twice: by the number
of records it was asked for and by `--budget`, the characters of its text, and `cutBy` says which of
the two stopped it, so a caller sees that a larger limit would not help and continues by the cursor.

Writing is off unless the command was started with `--allow-writes`. A session that writes previews a
change as an exact list of ranges, and applies it only if every file is unchanged since the preview and
every range still holds the text the plan predicted; otherwise it writes nothing at all. Applying a plan
returns `undoPlanId`, which puts every touched file back as it was; the undo is a plan like any other,
so it is applied by the same `apply_change` and refuses a file that changed after the write. A write
compiles the projects that hold the file again, and the projects that depend on them, so an answer after
it describes the new code.

The map itself needs no tool at all: installing the package is enough for a build, and a repository
that builds from sources imports `src/AI.Assist.Tasks/build/AI.Assist.targets` and gets the same
result.

The repository root is the nearest directory up from `--root` that has a `.git` or a solution
(`*.slnx`, then `*.sln`); a directory with neither is used as is, so the tool also works in a folder
that is not a repository. A revision is `git rev-parse HEAD`, plus `-dirty` when the work tree has
changes, and `nogit` when git is absent or the directory is not its repository.

Exit codes: `0` for success; `1` for a stale or missing snapshot, for `publish` without a work
directory, and for an `init` conflict; `2` for a usage error; `3` when the guidance is not embedded in
the build.

