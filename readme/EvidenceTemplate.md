## What it changes for an agent

An agent with the map and an agent without it were asked the same questions about one solution and
judged against a key written before either ran. The solution was a library of 583 C# files without a
container; the two arms were the same commit, and outside `.ai/` they held the same 698 files, byte for byte. The only difference was the presence of the map, and the model was the same in
both arms.

| Questions | Without `.ai/` | With `.ai/` |
|---|---|---|
| All 57, a scenario each | 43 (75 %) | **53 (93 %)** |
| └ 41 about the code | 38 (93 %) | 39 (**95 %**) |
| └ 16 about the map itself | 5 (31 %) | **14 (88 %)** |
| 10 short single-fact questions | 7 | **10** |

The 10 answers the map added are almost all of one kind. A question whose answer *is* a location, a
count or a reverse edge is answered from an entry; a question whose answer is a behaviour is not:

| What was asked | Without `.ai/` | With `.ai/` |
|---|---|---|
| G1 — declarations, files, line spans, counters | 5/8 | **8/8** |
| G2 — reverse edges, usages, implementation | 6/8 | **8/8** |
| G3/G4 — the shape of the solution, interface members | 7/7 and 6/6 | 7/7 and 6/6 |
| G5 — method bodies, behaviour, exceptions | 8/8 | 8/8 |
| G8 — the contents of the map | 2/6 | **6/6** |

Both arms read the sources for G5 and both answered it correctly: the map holds a signature, a span
and a description, never a body. What it removes is the search, not the reading. An agent looking for
the callers of one method made two calls with the map — read the `usedBy` edge, confirm in the source
at its `span` — and three without it, grepping for the name.

### What it costs

A map is an index, so it is paid for once and read many times, and that decides whether it is worth
turning on:

| | Without `.ai/` | With `.ai/` |
|---|---|---|
| 57 scenarios: calls | 117 | **82** |
| 57 scenarios: lines read | 3901 | **2256** |
| 10 single-fact questions: calls | **42** | 51 (+21 %) |
| └ about the code (7 of them) | **3.0 per question** | 4.0 (+33 %) |

On the long series the map read 1.7 times less text and made 30 % fewer calls. On the short questions
it was dearer in 7 of 10, because an agent that has a map consults it first and then opens the source
anyway: 36 of its 51 calls read `.ai/`. The publication is not free either, though it is a build step
rather than a call.

### When to turn it on

It pays when the answer is a reference or a count — *where is this declared, who calls it, what breaks
if I change this signature, how is the solution put together* — and when the questions come in a
series, so that the build and the first lookup are amortised over many answers.

It does not pay when the answer is a meaning. An agent that must explain *what a method does* reads the
source in both cases, and the map only adds a lookup in front of that read. It does not pay for a single
short question either, where the two extra calls cost more than the search they save.

Two limits of the numbers are worth knowing. They were measured on one library, one model and 67
questions, so the direction of the difference is solid and the exact percentages are not. They were
also measured on a project without a container: the section *Facts of a container generator* is a
second source of answers — which implementation serves a contract, with which lifetime and tag — that
this series did not exercise, so the map is worth at least this much where a container is in use.

