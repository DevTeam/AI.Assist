## Build and packages

The build of this repository is a .NET console application, so a local step and a CI step are the
same command. The list below is the set of commands the build registers:

<!-- ai-assist:build-steps -->
`AI_ASSIST_VERSION` stamps a version into the packages and into the generator version of the map.

**Check** (`main.yml`) runs on every push to `master` and on every pull request: the solution
builds and its tests run once per framework of the tool (`net10.0` and `net11.0`, in parallel, one
job per framework on `ubuntu-latest`), and the `net11.0` job also runs `verify` as a gate that
fails when `.ai/` no longer matches the sources. A separate `check-windows` job builds and tests
the `net11.0` framework on `windows-latest`, so the task, the command line and the watcher are
checked on the platform most of their users work on. Then the packages pack once, the sample
consumer builds against them and their identity and contents are validated, kept as the
`nuget-packages` artifact.

**Release** (`packages.yml`) runs on a version tag such as `1.0.0` or `1.0.0-preview.1` — canonical
SemVer, no `v` prefix — or manually by **Actions → Release → Run workflow** with the version in
`tag`; a manual run without that tag builds the selected branch and cannot publish. The workflow
builds and tests the tagged commit once per framework of the tool in parallel, packs the packages
with the tag version, packs and validates the MCP Bundle with the `mcpb` build target, validates
their identity and contents, and keeps the NuGet and MCP Bundle artifacts for 30 days. The
`server.json` artifact records the GitHub Release URL and the exact SHA-256 of the `.mcpb` file for
MCP Registry metadata.

Publishing is a separate job and never happens automatically: it runs only when a manual run has
`publish` checked, and only for a version that has a tag. It needs the `NUGET_USER` secret and the
`nuget` environment; existing versions are skipped, so a partial publication is resumed by rerunning
the job. Every version tag creates a GitHub Release with the `.mcpb` asset; prerelease versions such
as `1.0.0-beta07` are marked as prereleases. Publishing MCPB metadata to MCP Registry needs the
separate `registry_publish` switch and the protected `mcp-registry-publish` environment, and runs
after the GitHub Release exists. Until a release is asked for, a tag just produces the artifact and
GitHub Release.

