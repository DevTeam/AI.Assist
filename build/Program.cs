using AI.Assist.Build.Core.Targets;

// Every target is created by the composition and named by the root, so a new target is one line
// here and one constructor parameter there. Pure.DI owns the lifetime: the command registry, the
// environment and the process runner are shared by all targets.
DI.Setup(nameof(Composition))
    .Hint(Hint.ThreadSafe, "Off")
    .Root<RootTarget>("Root");

return await new Composition().Root.RunAsync(CancellationToken.None);
