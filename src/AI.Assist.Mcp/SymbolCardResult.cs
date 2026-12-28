namespace AI.Assist.Mcp;

/// <summary>
/// What every answer of a session carries besides its own records: the directory it describes, the
/// level it was obtained at, the reason that level is not a higher one, and the generation of the code
/// it was produced from.
/// </summary>
/// <remarks>
/// The interface exists so an answer cannot be added without the provenance. A list without the reason
/// a session could not compile reads as a statement about code that was never bound, and that is the
/// failure this contract is here to prevent.
/// </remarks>
public interface IAnswered
{
    string Root { get; set; }

    /// <summary><c>map</c> or <c>compilation</c>.</summary>
    string Tier { get; set; }

    /// <summary>Why a higher level was not reached, or an empty string.</summary>
    string Reason { get; set; }

    /// <summary>The generation of the session this answer was produced from.</summary>
    int Generation { get; set; }

    /// <summary>
    /// True when a source file changed after the compilation this answer describes was built. The
    /// answer is not wrong about the code as it was; it may be wrong about the code as it is now, and a
    /// caller that sees this flag calls <c>session_load</c> again before trusting a span or a signature.
    /// </summary>
    bool Stale { get; set; }
}

/// <summary>The answer about one declaration: its card and where the question pointed.</summary>
public sealed class SymbolCardResult : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The declaration the answer is about, or <c>null</c> when the question named none.</summary>
    public SymbolInfo? Symbol { get; set; }

    /// <summary>The file the question named, relative to the root of the session.</summary>
    private string? _file;
    public string File { get => _file ?? Symbol?.File ?? string.Empty; set => _file = value; }

    public System.Collections.Generic.IReadOnlyList<DeclarationLocation> Locations =>
        Symbol is { Declarations.Count: > 0 } card ? card.Declarations :
        Symbol is { File.Length: > 0 } single ? [new DeclarationLocation(single.File, single.Span)] : [];

    /// <summary>1-based <c>line:column</c> the question pointed at, or an empty string for a card by id.</summary>
    public string At { get; set; } = string.Empty;

    /// <summary>
    /// The declaration the position sits inside, when the position is in a body rather than on a
    /// declaration. A reader that asked what is here usually wants both: the member under the caret and
    /// the method that contains it.
    /// </summary>
    public SymbolInfo? Enclosing { get; set; }

    /// <summary>The text of the line the question pointed at, trimmed.</summary>
    public string Text { get; set; } = string.Empty;
}
