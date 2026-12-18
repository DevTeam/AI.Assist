using System;
using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>One declaration after the projects of the solution have been merged.</summary>
public sealed class SolutionSymbol
{
    public SolutionSymbol(string id, string project, string framework, string file, string signature, string kind, string span, string documentation, string[] declaredHere, string[] usedBy)
    {
        Id = id;
        Project = project;
        Framework = framework;
        File = file;
        Signature = signature;
        Kind = kind;
        Span = span;
        Documentation = documentation;
        DeclaredHere = declaredHere;
        UsedBy = usedBy;
    }

    public string Id { get; }

    public string Project { get; }

    /// <summary>The framework this declaration was compiled for, empty when the project names one.</summary>
    public string Framework { get; }

    public string File { get; }

    public string Signature { get; }

    public string Kind { get; }

    public string Span { get; }

    /// <summary>What the declaration does, as its comment says it, for the rendered map.</summary>
    public string Documentation { get; }

    /// <summary>Projects that declare a declaration with this id; more than one for a shared file.</summary>
    public string[] DeclaredHere { get; }

    /// <summary>Documentation ids that refer to this one anywhere in the solution.</summary>
    public string[] UsedBy { get; }
}

/// <summary>The whole solution after a merge: what the snapshot and the map are rendered from.</summary>
public sealed class SolutionMap
{
    public List<IndexResult> Projects { get; } = new List<IndexResult>();

    public List<SolutionSymbol> Symbols { get; } = new List<SolutionSymbol>();

    /// <summary>
    /// Lines the symbol files hold: one per declaration, so a partial type counts once per file while
    /// <see cref="Symbols"/> holds it once. A header that names the first as the second is a fact a
    /// reader counts on and finds wrong.
    /// </summary>
    public int SymbolRows { get; set; }

    /// <summary>Declarations whose comment a reader can use, so the map can say how much it explains.</summary>
    public int Documented { get; set; }

    public List<FileCard> Files { get; } = new List<FileCard>();

    public string Revision { get; set; } = string.Empty;

    public string Fingerprint { get; set; } = string.Empty;

    public List<string> Diagnostics { get; } = new List<string>();
}
