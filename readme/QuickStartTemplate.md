## Quick start

```bash
dotnet add package AI.Assist          # the map is written by the build of this project
dotnet build                          # obj/ai/<Project>/ appears inside obj/
dotnet tool install -g AI.Assist.Cli  # the ai-assist command
dotnet ai-assist init                 # once: a marked block in AGENTS.md and CLAUDE.md,
                                      # the code-map skill, and .ai-assist.json
dotnet ai-assist publish              # .ai/ for the repository, from the last build
```

After this an agent opens `.ai/MAP.md` first, filters `.ai/symbols/<Project>.ndjson` for a
declaration, and reads the source at the entry's `span`. Nothing else has to be configured: the
package brings the MSBuild task, its targets and the source generator.

Nothing changes for a project that does not install the package: `obj/ai/` is not created for it,
and the generator stays quiet because the MSBuild properties it reads are absent.

This is the shortest path through all four ways at once. Each one can also be used on its own, and
the next section says which is which and what each costs.

