using System;

namespace AI.Assist.Mcp;

/// <summary>One project a change reaches, and the path by which it reaches it.</summary>
public sealed class ImpactEntry
{
    public string Project { get; set; } = string.Empty;

    public string AssemblyName { get; set; } = string.Empty;

    /// <summary>
    /// The chain of projects from the declaring one to this one. A direct dependency has one link;
    /// a project two steps away has three. The chain is what lets a reader decide whether a change is
    /// its own or belongs to somebody else's project.
    /// </summary>
    public string[] Via { get; set; } = Array.Empty<string>();

    /// <summary>True when this project uses the declaration itself rather than through another one.</summary>
    public bool Direct => Via.Length == 2;

    /// <summary>
    /// True when the project references a test framework. It is a statement about a reference, not
    /// about the name of the project: a test project that is named otherwise is still a test project.
    /// </summary>
    public bool IsTest { get; set; }

    /// <summary>Test-project members referencing this contract or one of its implementations.</summary>
    public string[] TestMembers { get; set; } = [];

    /// <summary>The places of this project that use the declaration.</summary>
    public int Uses { get; set; }

    /// <summary>The files of this project that use the declaration, relative to the root of the session.</summary>
    public string[] Files { get; set; } = Array.Empty<string>();
}

/// <summary>What a change to one declaration reaches.</summary>
public sealed class ImpactResult : IPagedResult, IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    /// <summary>The declaration the answer is about.</summary>
    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    /// <summary>The project that declares it, which is the only one a change to it starts from.</summary>
    public string DeclaringProject { get; set; } = string.Empty;

    /// <summary>The projects the answer covers, so a caller sees what was searched and what was not.</summary>
    public string[] Searched { get; set; } = Array.Empty<string>();

    /// <summary>The projects a change reaches, nearest first.</summary>
    public ImpactEntry[] Projects { get; set; } = Array.Empty<ImpactEntry>();

    /// <summary>How many projects a change reaches, which may exceed the ones the answer holds.</summary>
    public int Count { get; set; }

    /// <summary>How many of them are test projects, over the whole set and not only over this page.</summary>
    public int Tests { get; set; }

        public bool Truncated { get; set; }

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    public string? NextCursor { get; set; }

    public int Generation { get; set; }

    public bool Stale { get; set; }
}
