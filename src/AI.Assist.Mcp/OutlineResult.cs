using System;

namespace AI.Assist.Mcp;

/// <summary>One declaration of a file, in the order it is written.</summary>
public sealed class OutlineEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>A signature on one line, exactly as the map spells it.</summary>
    public string Signature { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the declaration.</summary>
    public string Span { get; set; } = string.Empty;

    /// <summary>
    /// How deeply the declaration is nested: a type at the top of a namespace is 0, its members are 1
    /// and the members of a nested type are 2. The number is the shape of the file, which is what a
    /// reader wants before opening it.
    /// </summary>
    public int Depth { get; set; }

    /// <summary>
    /// The documentation id of the type that contains the declaration, or an empty string for a member
    /// that no type contains. It lets a reader ask for the container without deriving an id from a span.
    /// </summary>
    public string Container { get; set; } = string.Empty;

    /// <summary>
    /// The first sentence of the comment of the declaration, or an empty string when it is undocumented.
    /// One sentence and not the whole description: an outline is a list, and a description of every
    /// member of a file would cost the budget of an answer several times over.
    /// </summary>
    public string Documentation { get; set; } = string.Empty;
}

/// <summary>
/// The declarations of one file, in file order. It answers what a file is made of without reading the
/// file: the members of a type, their spans and how they nest.
/// </summary>
public sealed class OutlineResult : IPagedResult, IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    /// <summary>The file the answer describes, relative to the root of the session.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>The project that compiles the file, or the one the map attributes it to.</summary>
    public string Project { get; set; } = string.Empty;

    public OutlineEntry[] Entries { get; set; } = Array.Empty<OutlineEntry>();

    /// <summary>The number of declarations of the file, which may exceed the ones the answer holds.</summary>
    public int Count { get; set; }

        public bool Truncated { get; set; }

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    /// <summary>The cursor that continues this answer, or <c>null</c> when there is nothing left.</summary>
    public string? NextCursor { get; set; }

    public int Generation { get; set; }

    public bool Stale { get; set; }
}
