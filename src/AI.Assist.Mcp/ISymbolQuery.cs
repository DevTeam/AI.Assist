using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;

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

    public List<DeclarationLocation> Declarations { get; } = new();
}

/// <summary>
/// A list answer that can be continued. The interface exists so a paginated answer cannot be added
/// without the paging: a new kind of answer that forgets <see cref="NextCursor"/> is a compile error
/// instead of an answer that silently stops after its first page.
/// </summary>
public interface IPagedResult
{
    /// <summary>True when more records matched than the answer holds.</summary>
    bool Truncated { get; set; }

    /// <summary>
    /// What cut the answer: <c>count</c> when the limit of records was reached, <c>budget</c> when the
    /// characters of the answer were, or an empty string when nothing was cut. A caller that sees
    /// <c>budget</c> knows that a larger limit would not help and that the answer is continued by its
    /// cursor instead.
    /// </summary>
    string CutBy { get; set; }

    /// <summary>The cursor that continues this answer, or <c>null</c> when there is nothing left.</summary>
    string? NextCursor { get; set; }
}

/// <summary>What a search found, and whether it was cut.</summary>
public sealed class SymbolSearchResult : IPagedResult, IAnswered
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

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    /// <summary>The cursor that continues this answer, or <c>null</c> when there is nothing left. A caller passes
    /// it back as <c>cursor</c>; the answer then continues after the last record it received, so a
    /// continued answer never repeats or loses a record, even when the code changed in between.
    /// </summary>
    public string? NextCursor { get; set; }

    public int Generation { get; set; }

    public bool Stale { get; set; }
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
public sealed class ReferenceResult : IPagedResult, IAnswered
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

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    /// <summary>The cursor that continues this answer, or <c>null</c> when there is nothing left.</summary>
    public string? NextCursor { get; set; }

    public int Generation { get; set; }

    public bool Stale { get; set; }
}

/// <summary>
/// Questions about declarations of the code this session holds: a search by name, the card of one
/// declaration and the places it is used.
/// </summary>
/// <remarks>
/// A list answer is paginated by a cursor and not by an offset: the cursor names the last record the
/// caller received, so a page that follows it neither repeats nor skips a record when the code changes
/// between the two calls.
/// </remarks>
public interface ISymbolQuery
{
    /// <summary>
    /// Declarations whose name contains <paramref name="query"/>, ordered by documentation id. The
    /// search is over the projects the session already loaded and never loads one itself. With
    /// <paramref name="inDocumentation"/> the comment of a declaration is searched as well, which answers
    /// "which type is about this" rather than "which declaration is named this".
    /// </summary>
    SymbolSearchResult Find(
        string query,
        int limit,
        string? cursor = null,
        bool inDocumentation = false,
        CancellationToken cancellationToken = default);

    /// <summary>The card of one declaration by documentation id.</summary>
    SymbolCardResult Get(string id, CancellationToken cancellationToken = default);

    /// <summary>The places a declaration is used, across the projects the session holds.</summary>
    ReferenceResult References(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The family of a type: the chain it extends, the interfaces it implements and the types that
    /// extend or implement it, across the projects the session holds.
    /// </summary>
    HierarchyResult Hierarchy(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The problems the compiler reports about the code the session holds. Analyzers are not run: a
    /// session compiles, and a rule that lives in an analyzer is the statement of a package this
    /// session never loaded, so the answer says what it covers instead of implying a clean project.
    /// </summary>
    DiagnosticsResult Diagnostics(
        string? project,
        int limit,
        string? cursor = null,
        string? severity = null,
        string? id = null,
        string? file = null,
        CancellationToken cancellationToken = default, bool includeGenerated = true);

    /// <summary>
    /// What a change to one declaration reaches: the projects that reference the one that declares it,
    /// at any depth, with their uses and whether they are test projects.
    /// </summary>
    ImpactResult Impact(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The declaration at a position: the member the file, line and column point at, and the member
    /// that contains it when the position is in a body. A caller that has a place in a file and no id
    /// is the case this answers.
    /// </summary>
    SymbolCardResult At(string file, int line, int column, CancellationToken cancellationToken = default);

    /// <summary>
    /// The declarations of one file in the order they are written, with how deeply each of them nests
    /// and the type that contains it. It is the question a reader asks before opening a file: what is
    /// in it, and where.
    /// </summary>
    OutlineResult Outline(string file, int limit, string? cursor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every written form of the name of a declaration, its declarations included, with the offset of
    /// each in its file. This is what a rename has to replace, and it is exact: the offsets come from the
    /// syntax the session compiled, not from a search for the text.
    /// </summary>
    IReadOnlyList<NameOccurrence> Names(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// One symbol of a compilation as a card, in the shape of the map. It is public because every answer
    /// of this server that names a declaration spells it here: a tool that answered with a card of its
    /// own would be a second idea of what a signature and a span are, and a caller could no longer
    /// compare two answers.
    /// </summary>
    SymbolInfo ToCard(ISymbol symbol, LoadedProject project, CancellationToken cancellationToken = default);

    /// <summary>
    /// The syntax nodes of the declaration of a symbol, mapped to the node the map records: the whole
    /// field declaration for a field rather than the name of one variable, and the declaration itself
    /// for a member or a type. The nodes are ordered by file path, then by position, which is the order
    /// the map records the spans of a partial declaration in.
    /// </summary>
    IReadOnlyList<SyntaxNode> DeclarationNodes(ISymbol symbol);

    /// <summary>
    /// One problem of a compilation as the answer spells it: the same rule id, severity, span and line
    /// as the answer of <c>diagnostics</c>, whichever tool produced it.
    /// </summary>
    DiagnosticItem ToItem(LoadedProject project, Diagnostic diagnostic);
}

public sealed record DeclarationLocation(string File, string Span);
