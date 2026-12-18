using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>The result of indexing one project, before it is written to disk.</summary>
public sealed class IndexResult
{
    public string Project { get; set; } = string.Empty;

    public string ProjectPath { get; set; } = string.Empty;

    /// <summary>
    /// The target framework the map describes: one project of a multi-targeted build has one map per
    /// framework, because each framework compiles its own set of declarations.
    /// </summary>
    public string Framework { get; set; } = string.Empty;

    public string Role { get; set; } = "src";

    public string Fingerprint { get; set; } = string.Empty;

    public string Revision { get; set; } = string.Empty;

    public List<SymbolEntry> Symbols { get; } = new List<SymbolEntry>();

    public List<FileCard> Files { get; } = new List<FileCard>();

    public List<string> Diagnostics { get; } = new List<string>();

    /// <summary>
    /// The facts a container generator reported about the compositions of this project, or an empty
    /// attachment when the project has none. They are never derived from the sources: the generator is
    /// the author, and the map only carries its statement.
    /// </summary>
    public DiFactsAttachment DiFacts { get; set; } = DiFactsAttachment.None;
}
