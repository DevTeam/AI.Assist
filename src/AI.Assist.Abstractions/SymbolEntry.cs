using System;

namespace AI.Assist.Abstractions;

/// <summary>One declaration of a project: a signature and its edges, never a body.</summary>
public sealed class SymbolEntry
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Namespace { get; set; } = string.Empty;

    /// <summary>class, struct, interface, record, enum, delegate, method, constructor, property, field, event.</summary>
    public string Kind { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Accessibility { get; set; } = string.Empty;

    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c> of the declaration.</summary>
    public string Span { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    /// <summary>Documentation ids this declaration refers to.</summary>
    public string[] Dependencies { get; set; } = Array.Empty<string>();

    /// <summary>Documentation ids of declarations that refer to this one.</summary>
    public string[] UsedBy { get; set; } = Array.Empty<string>();

    public string Documentation { get; set; } = string.Empty;

    public bool IsObsolete { get; set; }

    /// <summary>SHA256 of the declaration text, so a change is visible without diffing the whole index.</summary>
    public string Hash { get; set; } = string.Empty;
}
