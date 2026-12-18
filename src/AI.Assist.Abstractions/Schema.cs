namespace AI.Assist.Abstractions;

/// <summary>
/// Names, paths and markers of the code map format. Changing a value here is a schema change:
/// bump <see cref="SchemaVersion"/> and keep the reader able to refuse an incompatible version.
/// The values sit on the contract rather than on an implementation, because a reader and a writer
/// that refer to the same constant cannot disagree about the name of a file.
/// </summary>
public interface IMapSchema
{
    /// <summary>
    /// Version 3 made a target framework a part of the identity of a project: a project built for
    /// several frameworks has one map per framework, and a reader of an older map would take one
    /// framework for the whole project.
    /// </summary>
    const int SchemaVersion = 3;

    const string WorkDirectory = "obj/ai";
    const string SnapshotDirectory = ".ai";

    const string SymbolsFileName = "symbols.ndjson";
    const string FilesFileName = "files.ndjson";
    const string ProjectManifestFileName = "manifest.json";
    const string SolutionManifestFileName = "MANIFEST.json";
    const string MapFileName = "MAP.md";
    const string BlockFileName = "AGENTS.block.md";
    const string InstallManifestFileName = ".ai-assist.json";
    const string SkillsDirectory = ".agents/skills/code-map";
    const string ClaudeSkillsDirectory = ".claude/skills/code-map";

    const string BeginMarker = "<!-- ai-assist: begin (generated, do not edit) -->";
    const string EndMarker = "<!-- ai-assist: end -->";

    /// <summary>Upper bound of the generated MAP.md, in characters of rendered Markdown.</summary>
    const int MapBudget = 15000;

    const string ToolCommand = "ai-assist";
}
