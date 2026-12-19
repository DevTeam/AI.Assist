## What it gives an agent

Measured on one solution — 583 C# files, no container — with the same model, the same commit, and
`.ai/` as the only difference between the arms. Every answer was judged against a key written first.

| | Without `.ai/` | With `.ai/` |
|---|---|---|
| 57 questions, one scenario each | 42 (74 %) | **53 (93 %)** |
| 10 short single-fact questions | 7 | **10** |

The gain is one kind of question. Where the answer *is* a location, a count or an edge, the map
answers it directly; where the answer is a behaviour, it cannot:

| Asked about | Without | With |
|---|---|---|
| declarations, files, line spans, counters | 5/8 | **8/8** |
| reverse edges, usages, implementations | 6/8 | **8/8** |
| the map's own contents | 1/6 | **6/6** |
| method bodies, behaviour, exceptions | 8/8 | 8/8 |

Both arms read the sources to explain what a method does. The map removes the search, not the
reading: finding the callers of one method took two calls with it — read the `usedBy` edge, confirm
in the source at its `span` — and three without it.

### What it saves

The same 57 questions, counted from the tool calls of both arms:

| | Without `.ai/` | With `.ai/` |
|---|---|---|
| tool calls | 117 | **94 (−20 %)** |
| lines of tool output that entered the context | 3306 | **2443 (−26 %)** |
| searches over the sources | 39 | **14** |
| distinct paths and patterns looked up | 103 | **76** |

The saving is in what reaches the model, not in what is touched on disk. With the map an agent
parses the symbol files inside a script and passes one compact answer back — 106 000 lines were read
that way in this arm and never became context — where without it every lookup returns a block of
source text that stays in the conversation for the rest of the session. That is why the same work
costs a quarter less context: the fetched text is not re-sent with every later step.

### The skill on top of the data

`dotnet ai-assist init` also installs a skill. On the same map it changed one answer out of 57
(53 → 54) and cost a quarter more calls, and on the ten short questions it changed none for the
better (10 → 9). It earns its place by teaching *how* to read the map rather than by knowing more:
an agent with it stops parsing whole symbol files (97 000 lines parsed in bulk without it, none with
it) and filters them by `file` instead.

## When to use it

Turn the map on when the answers you need are references or counts — *where is this declared, who
calls it, what breaks if I change this signature, how is the solution laid out* — and when the
questions come in a series, so the build is paid once for many answers.

Skip it when the answers are meanings. An agent asked what a method does reads the source either way
and only adds a lookup in front of it. A single short question is the other case to think about: in
this series the ten of them took 2.7 calls each against 1.7 for a question of the longer set, because
the lookup and the source read are both paid for one fact.

Two limits: the numbers come from one library, one model and 67 questions, so the direction of the
difference is solid and the percentages are not; and the solution had no container, so the
*Facts of a container generator* section — which implementation serves a contract, with which
lifetime and tag — was never exercised here and adds to this.

