using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace AI.Assist.Tests.Integration;

/// <summary>Edits a compilation the way an IDE does: the edited tree replaces its old version.</summary>
internal sealed class CompilationEditor
{
    private Compilation _compilation;
    private readonly Dictionary<string, SyntaxTree> _trees;
    private readonly string _baseDirectory;

    /// <summary>
    /// A path a test writes is relative to the repository root, the way a reader of the map knows a
    /// file; a syntax tree is keyed by its full path, the way the compiler knows it.
    /// </summary>
    public CompilationEditor(Compilation compilation, string baseDirectory)
    {
        _compilation = compilation;
        _baseDirectory = baseDirectory;
        _trees = new Dictionary<string, SyntaxTree>(StringComparer.OrdinalIgnoreCase);
        foreach (var tree in compilation.SyntaxTrees)
        {
            _trees[tree.FilePath] = tree;
        }
    }

    private string Full(string path) =>
        Path.IsPathRooted(path)
            ? path
            : Path.Combine(_baseDirectory, path.Replace('/', Path.DirectorySeparatorChar));

    public CompilationEditor Replace(string path, string oldText, string newText)
    {
        var full = Full(path);
        var tree = _trees[full];
        var text = tree.GetText().ToString();
        var position = text.IndexOf(oldText, StringComparison.Ordinal);
        if (position < 0)
        {
            throw new InvalidOperationException($"'{oldText}' is not in {path}.");
        }

        var changed = tree.GetText().WithChanges(new TextChange(new TextSpan(position, oldText.Length), newText));
        _trees[full] = tree.WithChangedText(changed);
        return this;
    }

    public CompilationEditor SetText(string path, string content)
    {
        var full = Full(path);
        var tree = _trees[full];
        _trees[full] = tree.WithChangedText(SourceText.From(content));
        return this;
    }

    public CompilationEditor AddFile(string path, string content)
    {
        var full = Full(path);
        _trees[full] = CSharpSyntaxTree.ParseText(content, (CSharpParseOptions)_compilation.SyntaxTrees.First().Options, full);
        return this;
    }

    public CompilationEditor RemoveFile(string path)
    {
        _trees.Remove(Full(path));
        return this;
    }

    public Compilation ToCompilation()
    {
        var trees = new List<SyntaxTree>(_compilation.SyntaxTrees);
        foreach (var tree in trees)
        {
            if (_trees.TryGetValue(tree.FilePath, out var replacement) && !ReferenceEquals(replacement, tree))
            {
                _compilation = _compilation.ReplaceSyntaxTree(tree, replacement);
            }
        }

        foreach (var pair in _trees)
        {
            if (!_compilation.SyntaxTrees.Any(tree => string.Equals(tree.FilePath, pair.Key, StringComparison.OrdinalIgnoreCase)))
            {
                _compilation = _compilation.AddSyntaxTrees(pair.Value);
            }
        }

        var removed = _compilation.SyntaxTrees
            .Where(tree => !_trees.ContainsKey(tree.FilePath))
            .ToImmutableArray();
        if (removed.Length > 0)
        {
            _compilation = _compilation.RemoveSyntaxTrees(removed);
        }

        return _compilation;
    }
}
