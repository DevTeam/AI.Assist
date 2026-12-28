namespace AI.Assist.Mcp;

/// <summary>
/// What a session says about itself before it answers a question about code: the directory it works
/// in, the maps the last build left, and the level at which it can answer.
/// </summary>
public sealed class SessionStatus
{
    /// <summary>The repository directory the session opened.</summary>
    public string Root { get; set; } = string.Empty;

    /// <summary>
    /// How an answer is produced. <c>map</c> reads the files a build wrote and needs no compiler, so a
    /// caller that sees it knows the answer comes from the last build rather than from the code as it
    /// is now. A caller must never be told a fact without the level it was obtained at.
    /// </summary>
    public string Tier { get; set; } = SessionTiers.Map;

    /// <summary>Why the session is not at a higher level, or an empty string.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>
    /// The generation of the session that answered, or 0 when nothing has been loaded yet. Every
    /// answer of the server carries it, and the status is the first answer a caller reads.
    /// </summary>
    public int Generation { get; set; }

    /// <summary>
    /// True when a source file changed after the compilation this session holds was built, so a
    /// question about the code as it was loaded may no longer describe the file on disk.
    /// </summary>
    public bool Stale { get; set; }

    public string Code { get; set; } = "compilation_not_loaded";
    public string NextAction { get; set; } = "session_load";

    public string[] DiscoveredProjects { get; set; } = [];

    public SessionProject[] Projects { get; set; } = [];

    /// <summary>The published snapshot, or <c>null</c> when <c>.ai/</c> holds none.</summary>
    public SessionSnapshot? Snapshot { get; set; }
}

/// <summary>One map the last build of the repository wrote.</summary>
public sealed class SessionProject
{
    public int Generation { get; set; }

    public string Project { get; set; } = string.Empty;

    /// <summary>The target framework, or an empty string for a project that names one framework.</summary>
    public string Framework { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    public string[] References { get; set; } = [];

    public int Files { get; set; }

    public int Declarations { get; set; }

    /// <summary>The first characters of the fingerprint, which is what a person compares by eye.</summary>
    public string Fingerprint { get; set; } = string.Empty;
}

/// <summary>The snapshot a person published into <c>.ai/</c>.</summary>
public sealed class SessionSnapshot
{
    public string Revision { get; set; } = string.Empty;

    public int Projects { get; set; }

    public int MapChars { get; set; }
}

/// <summary>The levels a session can answer at.</summary>
public static class SessionTiers
{
    /// <summary>Read from <c>obj/ai/</c> or <c>.ai/</c>: no compiler, no project evaluation.</summary>
    public const string Map = "map";

    /// <summary>Read from a compilation this process holds, so the answer describes unsaved code.</summary>
    public const string Compilation = "compilation";

    /// <summary>
    /// Nothing was answered. A server that was started without a fallback to the map reports this instead
    /// of describing older code: the answer names what is missing and what would make it answer, and the
    /// caller can tell a refusal from an empty result.
    /// </summary>
    public const string Refused = "refused";
}
