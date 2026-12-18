## Facts of a container generator

A compile-time container knows the object graph exactly, so it can report it instead of leaving an
agent to read generated code. AI.Assist owns the format of that report, and a container package
writes it: with Pure.DI it is the `Hint.AiAssist` setup hint.

```csharp
DI.Setup("Composition")
    .Hint(Hint.AiAssist, "On")
    .Bind<IService>().To<Service>()
    .Root<IService>("Root");
```

The generator writes `di.ndjson` to `$(AI_AssistFactsPath)`, which the build publishes and passes to
the compiler as `build_property.ai_assistfactspath`; the property is set whenever the map is on,
whether or not the project uses the generator of this package. The generator does not reference
AI.Assist and does not need it installed: without the property it falls back to
`obj/ai/<Project>/<framework>/di.ndjson`, or `obj/ai/<Project>/di.ndjson` for a project that names one
framework.

The map reads the file as the generator's own statement and never re-derives it from Roslyn. A file
of another `schema`, `generator` or `assembly` is refused with a reason and reported as a diagnostic
of the map; a missing file is a normal state, and a project without facts keeps exactly the three
files it had. `publish` copies the facts into `.ai/di/` as they are — not re-rendered, so the
fingerprint inside the file keeps matching the build — and `verify` reports a snapshot whose facts no
longer match the work directories. The record reference is in
[the format](agent-context/skills/code-map/references/format.md).

