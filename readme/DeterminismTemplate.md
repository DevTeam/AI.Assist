## Determinism and a stale map

Paths are relative to the repository root with forward slashes, records are sorted with
`StringComparer.Ordinal`, files are UTF-8 without a byte order mark and use `\n`. The map contains no
absolute paths, no dates, no machine names, no method bodies and no string literals, so two people
building one commit get the same bytes.

A stale map is worse than a missing one, so every artifact carries the fingerprint of its inputs:
`verify` refuses a snapshot that no longer matches, a reader may trust `obj/ai/` whose fingerprint
matches the sources, and the task rebuilds a map written by another generator version instead of
trusting it. A missing entry means "not indexed", not "does not exist": generated files under `obj/`
are compiled but not mapped, and so are local functions and `partial` members of another project.
What to do when the map is stale or absent is in
[the protocol](agent-context/skills/code-map/references/protocol.md).

