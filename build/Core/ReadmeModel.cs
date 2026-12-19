namespace AI.Assist.Build.Core;

/// <summary>
/// Everything the README page renders. The prose comes from <c>readme/*Template.md</c> and is passed
/// through unchanged; the lists that have to agree with the code are already in their place, because
/// the target replaced the marker of the template that asked for them.
/// </summary>
sealed record ReadmeModel(
    string Header,
    string Introduction,
    IReadOnlyList<ReadmeSection> Sections);

/// <summary>One section of the README: its heading, its prose and its generated lists.</summary>
sealed record ReadmeSection(string Text);

/// <summary>
/// One command of <c>ai-assist</c>: the name the parser accepts and the sentence the usage text of the
/// tool prints for it.
/// </summary>
sealed record ReadmeCommand(string Name, string Description);

/// <summary>One step of the build of this repository, as its target registered it.</summary>
sealed record ReadmeBuildStep(string Name, IReadOnlyList<string> Aliases, string Description);

/// <summary>One MSBuild property of the map: its name, its default and its meaning.</summary>
sealed record ReadmeProperty(string Name, string Default, string Description);

/// <summary>One tool the MCP server publishes: the name a client calls and the sentence it reads.</summary>
sealed record ReadmeTool(string Name, string Title);

/// <summary>
/// One package this repository publishes: the id a consumer installs, the framework it targets, the
/// command that installs it and the sentence that says what it is for.
/// </summary>
sealed record ReadmePackage(string Id, string Framework, string Install, string Description);
