using AI.Assist.Build.Core.Targets;

// Every target is created by the composition and named by the root, so a new target is one line
// here and one constructor parameter there. Pure.DI owns the lifetime: the command registry, the
// environment and the process runner are shared by all targets.
//
// RootCommand must be a singleton: a target registers its command through the registry, and the root
// parses the same instance. A transient command would collect the registrations of nobody.
DI.Setup(nameof(Composition))
    .Hint(Hint.ThreadSafe, "Off")
    .Singleton<RootCommand>()
    .Singleton<Settings>()
    .Singleton<Env>()
    .Singleton<ProcessRunner>()
    // The Razor pages are loaded once per instance, so one engine serves every render of a run.
    .Singleton<RazorTemplateEngine>()
    .Root<RootTarget>("Root");

return await new Composition().Root.RunAsync(CancellationToken.None);
