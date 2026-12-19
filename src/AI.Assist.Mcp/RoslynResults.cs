using System;
using System.Collections.Generic;

namespace AI.Assist.Mcp;

/// <summary>
/// What the compiler bound a position of a file to: the member overload resolution chose, the
/// candidates it refused, the alias the name stands for and the constant it folds to.
/// </summary>
/// <remarks>
/// The answer exists beside <c>symbol_at</c> and not instead of it. <c>symbol_at</c> names the
/// declaration a caret sits in, which a reader wants when it asks "what am I editing"; this answer
/// names what a name or a call means, which a reader wants when it asks "which overload is this".
/// No text search answers the second question and no map can: the map holds declarations, not the
/// binding the compiler made of one use of one.
/// </remarks>
public sealed class ResolveResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The file the question named, relative to the root of the session.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column</c> the question pointed at, or an empty string.</summary>
    public string At { get; set; } = string.Empty;

    /// <summary>The text of the line, trimmed, so a reader sees the question without opening the file.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>
    /// The syntax the position resolved at, such as <c>InvocationExpression</c>. A caller sees which
    /// node was asked about instead of guessing what the tool picked under the caret.
    /// </summary>
    public string Node { get; set; } = string.Empty;

    /// <summary>The symbol the node binds to, or <c>null</c> when nothing binds.</summary>
    public SymbolInfo? Symbol { get; set; }

    /// <summary>
    /// The candidates overload resolution refused, with their signatures. An ambiguous call names all
    /// of them here rather than reporting one symbol the compiler never chose.
    /// </summary>
    public SymbolInfo[] Candidates { get; set; } = Array.Empty<SymbolInfo>();

    /// <summary>
    /// Why no single symbol binds while candidates exist: <c>ambiguous</c>, <c>notFound</c>,
    /// <c>overloadResolutionFailure</c> or an empty string when the answer carries a symbol.
    /// </summary>
    public string CandidateReason { get; set; } = string.Empty;

    /// <summary>The full name an identifier is an alias of, or an empty string for anything else.</summary>
    public string Alias { get; set; } = string.Empty;

    /// <summary>True when the expression is a compile-time constant, so <see cref="Constant"/> means something.</summary>
    public bool HasConstant { get; set; }

    /// <summary>The constant value in the invariant culture, or an empty string.</summary>
    public string Constant { get; set; } = string.Empty;
}

/// <summary>
/// The problems the compiler finds in one file, counted over the text a caller supplied rather than
/// over the text on disk.
/// </summary>
/// <remarks>
/// A caller checks an edit it has not written yet: the text arrives as a parameter, the session
/// substitutes it into the tree it holds and reports what the compiler says about it. Nothing is
/// written, and the answer carries the same diagnostic shape as <c>diagnostics</c>, so a caller
/// compares it with the answer it would get after the write.
/// </remarks>
public sealed class CheckResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The file the answer describes, relative to the root of the session.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>
    /// <c>text</c> when the answer describes the text a caller sent, <c>file</c> when it describes the
    /// file as it is on disk. A reader has to know which of the two it is looking at.
    /// </summary>
    public string Checked { get; set; } = string.Empty;

    public DiagnosticItem[] Diagnostics { get; set; } = Array.Empty<DiagnosticItem>();

    /// <summary>The number of problems in the whole answer, which is what a caller acts on.</summary>
    public int Count => Diagnostics.Length;

    /// <summary>The number of them that are errors; a file with none compiles.</summary>
    public int Errors { get; set; }
}
