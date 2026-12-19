using System;

namespace AI.Assist.Mcp;

/// <summary>One type reached from another: a base, a derived type or an implementation.</summary>
public sealed class HierarchyEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    /// <summary>The file relative to the root of the session, or an empty string for a type outside it.</summary>
    public string File { get; set; } = string.Empty;

    public string Span { get; set; } = string.Empty;

    /// <summary>The assembly the type comes from, so a reader sees what is not part of this repository.</summary>
    public string Project { get; set; } = string.Empty;

    /// <summary>
    /// The first sentence of the comment of the type, or an empty string. It is filled for a type this
    /// repository declares and left empty for a framework or package type: a comment of another
    /// assembly is not in the compilation, and an empty field says "not described here" rather than
    /// nothing at all.
    /// </summary>
    public string Documentation { get; set; } = string.Empty;
}

/// <summary>The family of one type: what it extends, what extends it and what implements it.</summary>
public sealed class HierarchyResult : IPagedResult, IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    /// <summary>The type the answer is about.</summary>
    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>The first sentence of the comment of the type, or an empty string when it has none.</summary>
    public string Documentation { get; set; } = string.Empty;

    /// <summary>The chain a reader would write as <c>Derived : Middle : Base</c>, nearest first.</summary>
    public HierarchyEntry[] BaseTypes { get; set; } = Array.Empty<HierarchyEntry>();

    /// <summary>The interfaces the type implements, directly or through a base type.</summary>
    public HierarchyEntry[] Interfaces { get; set; } = Array.Empty<HierarchyEntry>();

    /// <summary>The types that extend or implement this one, from the loaded compilations.</summary>
    public HierarchyEntry[] DerivedTypes { get; set; } = Array.Empty<HierarchyEntry>();

        public bool Truncated { get; set; }

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    /// <summary>The cursor that continues the list of derived types, or <c>null</c> when there is none.</summary>
    public string? NextCursor { get; set; }

    public int Generation { get; set; }

    public bool Stale { get; set; }
}
