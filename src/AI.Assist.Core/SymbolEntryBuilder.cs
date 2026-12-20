using System;
using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>Builds <see cref="SymbolEntry"/> instances in a normalized, deterministic shape.</summary>
public sealed class SymbolEntryBuilder
{
    private readonly IHashing _hashing;
    private readonly List<string> _dependencies = new();
    private readonly List<string> _usedBy = new();

    public SymbolEntryBuilder(IHashing hashing, string id, string kind, string file, string project)
    {
        _hashing = hashing;
        Id = id;
        Kind = kind;
        File = file;
        Project = project;
    }

    public string Id { get; }

    public string Kind { get; }

    public string File { get; }

    public string Project { get; }

    public string Name { get; set; } = string.Empty;

    public string Namespace { get; set; } = string.Empty;

    public string Signature { get; set; } = string.Empty;

    public string Accessibility { get; set; } = string.Empty;

    public string Span { get; set; } = string.Empty;

    public string Documentation { get; set; } = string.Empty;

    public bool IsObsolete { get; set; }

    public IReadOnlyList<string> Dependencies => _dependencies;

    public IReadOnlyList<string> UsedBy => _usedBy;

    public SymbolEntryBuilder AddDependency(string reference)
    {
        if (!string.IsNullOrWhiteSpace(reference) && reference != Id)
        {
            _dependencies.Add(reference);
        }

        return this;
    }

    public SymbolEntryBuilder AddUsedBy(string reference)
    {
        if (!string.IsNullOrWhiteSpace(reference) && reference != Id)
        {
            _usedBy.Add(reference);
        }

        return this;
    }

    public SymbolEntry Build(string declarationText)
    {
        return new SymbolEntry
        {
            Id = Id,
            Name = Name,
            Namespace = Namespace,
            Kind = Kind,
            Signature = Signature,
            Accessibility = Accessibility,
            File = File,
            Span = Span,
            Project = Project,
            Dependencies = Normalized(_dependencies),
            UsedBy = Normalized(_usedBy),
            Documentation = Documentation,
            IsObsolete = IsObsolete,
            Hash = _hashing.Sha256(declarationText)
        };
    }

    private string[] Normalized(List<string> values)
    {
        var set = new SortedSet<string>(values, StringComparer.Ordinal);
        var result = new string[set.Count];
        set.CopyTo(result);
        return result;
    }
}
