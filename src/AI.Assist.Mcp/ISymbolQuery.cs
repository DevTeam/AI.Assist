using System;
using System.Collections.Generic;
using AI.Assist.Core;

namespace AI.Assist.Mcp;

/// <summary>
/// One declaration, in the shape the map uses. The fields have the same meaning as in a line of
/// <c>symbols.ndjson</c>, so an answer of a session can be compared with the map of the last build
/// without translating one into the other.
/// </summary>
public sealed class SymbolInfo
{
    /// <summary>The documentation id, which is the identity of a declaration in the whole tool.</summary>
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Namespace { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    /// <summary>A signature on one line, exactly as the map spells it.</summary>
    public string Signature { get; set; } = string.Empty;

    public string Accessibility { get; set; } = string.Empty;

    /// <summary>The file relative to the root of the session, with forward slashes.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the declaration.</summary>
    public string Span { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    /// <summary>The comment of the declaration, as one description.</summary>
    public string Documentation { get; set; } = string.Empty;

    public bool IsObsolete { get; set; }

    /// <summary>Every place the declaration is written, for a partial type.</summary>
    public string[] Spans { get; set; } = Array.Empty<string>();
}

/// <summary>What a search found, and whether it was cut.</summary>
public sealed class SymbolSearchResult
{
    public string Root { get; set; } = string.Empty;

    /// <summary>The level the answer was obtained at.</summary>
    public string Tier { get; set; } = SessionTiers.Compilation;

    /// <summary>Why the search could not run at that level, or an empty string.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The projects that were searched.</summary>
    public string[] Searched { get; set; } = Array.Empty<string>();

    public SymbolInfo[] Symbols { get; set; } = Array.Empty<SymbolInfo>();

    /// <summary>True when more declarations matched than the answer holds.</summary>
    public bool Truncated { get; set; }
}

/// <summary>One place a declaration is used.</summary>
public sealed class ReferenceLocation
{
    /// <summary>The declaration that uses the target, or an empty string when it is not a declaration.</summary>
    public string Id { get; set; } = string.Empty;

    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column</c> of the use.</summary>
    public string At { get; set; } = string.Empty;

    /// <summary>The line of code around the use, trimmed, so a reader sees it without opening the file.</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>The uses of a declaration.</summary>
public sealed class ReferenceResult
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    /// <summary>The declaration the uses were found for.</summary>
    public string Id { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public ReferenceLocation[] References { get; set; } = Array.Empty<ReferenceLocation>();

    /// <summary>The number of uses found, which may exceed the ones the answer holds.</summary>
    public int Count { get; set; }

    public bool Truncated { get; set; }
}

/// <summary>
/// Questions about declarations of the code this session holds: a search by name, the card of one
/// declaration and the places it is used.
/// </summary>
public interface ISymbolQuery
{
    /// <summary>
    /// Declarations whose name contains <paramref name="query"/>, ordered by documentation id. The
    /// search is over the projects the session already loaded and never loads one itself.
    /// </summary>
    SymbolSearchResult Find(string query, int limit);

    /// <summary>The card of one declaration by documentation id, or <c>null</c> when it is not held.</summary>
    SymbolInfo? Get(string id);

    /// <summary>The places a declaration is used, across the projects the session holds.</summary>
    ReferenceResult References(string id, int limit);
}
