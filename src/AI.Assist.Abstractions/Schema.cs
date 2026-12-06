namespace AI.Assist.Abstractions;

/// <summary>
/// Names, paths and markers of the code map format. Changing a value here is a schema change:
/// bump <see cref="SchemaVersion"/> and keep the reader able to refuse an incompatible version.
/// </summary>
public static class MapSchema
{
    public const int SchemaVersion = 1;

    public const string WorkDirectory = "obj/ai";
    public const string SnapshotDirectory = ".ai";

    public const string SymbolsFileName = "symbols.ndjson";
    public const string FilesFileName = "files.ndjson";
    public const string ProjectManifestFileName = "manifest.json";
    public const string SolutionManifestFileName = "MANIFEST.json";
    public const string MapFileName = "MAP.md";
    public const string BlockFileName = "AGENTS.block.md";
    public const string InstallManifestFileName = ".ai-assist.json";
    public const string SkillsDirectory = ".agents/skills/code-map";
    public const string ClaudeSkillsDirectory = ".claude/skills/code-map";

    public const string BeginMarker = "<!-- ai-assist: begin (generated, do not edit) -->";
    public const string EndMarker = "<!-- ai-assist: end -->";

    /// <summary>Upper bound of the generated MAP.md, in characters of rendered Markdown.</summary>
    public const int MapBudget = 15000;

    public const string ToolCommand = "ai-assist";
}
