using System.Collections.Immutable;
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

        // A repository checked out with core.autocrlf=true hands a raw string literal with CRLF
        // line breaks, while TempRepo writes the file and every map file with LF. Setting the text
        // as it comes makes the tree differ from the file by line breaks alone, which changes the
        // hash of a declaration and makes the map look changed. Normalizing here keeps the test
        // about the rules it changes and not about the git configuration of the machine.
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal);
        _trees[full] = tree.WithChangedText(SourceText.From(normalized));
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

    /// <summary>
    /// Re-parses every tree with the given symbols, the way a build that changed DefineConstants does.
    /// The text stays the same: only the symbols of the compilation differ.
    /// </summary>
    public CompilationEditor WithPreprocessorSymbols(params string[] symbols)
    {
        foreach (var path in _trees.Keys.ToList())
        {
            var tree = _trees[path];
            var options = ((CSharpParseOptions)tree.Options).WithPreprocessorSymbols(symbols);
            _trees[path] = CSharpSyntaxTree.ParseText(tree.GetText().ToString(), options, path);
        }

        return this;
    }

    /// <summary>Adds a reference assembly to the compilation, the way a build with another reference does.</summary>
    public CompilationEditor AddReference(MetadataReference reference)
    {
        _compilation = _compilation.AddReferences(reference);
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
