using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using AI.Assist.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AI.Assist.Core;

/// <summary>
/// Extracts the map of one project from a Roslyn compilation. The extraction knows nothing about how
/// the compilation was obtained, so the MSBuild task (which builds one from a file list) and the
/// source generator (which is handed the real one of the IDE) describe a project the same way. That is
/// what makes the two paths interchangeable: a map written during a design-time build is the map the
/// task would have written.
/// </summary>
public sealed class CompilationIndexer : ICompilationIndexer
{
    private readonly IFingerprintBuilder _fingerprintBuilder;
    private readonly IDocumentationReader _documentationReader;
    private readonly ISymbolEdges _symbolEdges;
    private readonly ISymbolFormat _symbolFormat;
    private readonly IFileCards _fileCards;
    private readonly IMapPaths _paths;
    private readonly IHashing _hashing;
    private readonly IDiFactsProvider _diFacts;

    public CompilationIndexer(
        IFingerprintBuilder fingerprintBuilder,
        IDocumentationReader documentationReader,
        ISymbolEdges symbolEdges,
        ISymbolFormat symbolFormat,
        IFileCards fileCards,
        IMapPaths paths,
        IHashing hashing,
        IDiFactsProvider diFacts)
    {
        _fingerprintBuilder = fingerprintBuilder;
        _documentationReader = documentationReader;
        _symbolEdges = symbolEdges;
        _symbolFormat = symbolFormat;
        _fileCards = fileCards;
        _paths = paths;
        _hashing = hashing;
        _diFacts = diFacts;
    }

    public string DefaultGeneratorVersion => "0.0.0";

    public IndexResult Index(Compilation compilation, IndexRequest request, CancellationToken cancellationToken)
    {
        // The compilation is the truth about the text: an editor passes the buffer a person is typing,
        // which is not on disk yet. Both the map and its fingerprint are built from that text, so a
        // design-time map describes the code in front of the person and not the last save. Paths are
        // keyed in the canonical form of the request, because a syntax tree keeps the spelling the
        // compiler received (backslashes on Windows) and a request keeps the map form (forward slashes).
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var path = _paths.Canonicalize(tree.FilePath);
            if (path.Length > 0)
            {
                texts[path] = tree.GetText(cancellationToken).ToString();
            }
        }

        var result = Index(compilation, request, texts, cancellationToken);
        result.DiFacts = _diFacts.Read(request);
        if (result.DiFacts.Diagnostic.Length > 0)
        {
            result.Diagnostics.Add(result.DiFacts.Diagnostic);
        }

        result.Fingerprint = _fingerprintBuilder.Build(request, file => TextOf(texts, file));
        return result;
    }

    public IndexResult Index(
        Compilation compilation,
        IndexRequest request,
        IReadOnlyDictionary<string, string> texts,
        CancellationToken cancellationToken)
    {
        var result = new IndexResult
        {
            Project = request.ProjectName,
            ProjectPath = _paths.Normalize(request.ProjectPath),
            Framework = request.Framework,
            Role = request.Role
        };

        var baseDirectory = _paths.TrimTrailingSlash(request.BaseDirectory);

        // The trees of a compilation may arrive in any order, and the map must not depend on it.
        var ordered = new List<SyntaxTree>(compilation.SyntaxTrees);
        ordered.Sort((left, right) => string.CompareOrdinal(left.FilePath, right.FilePath));

        var filesByTree = new Dictionary<SyntaxTree, string>();
        foreach (var tree in ordered)
        {
            filesByTree[tree] = _paths.Relative(baseDirectory, tree.FilePath);
        }

        var declarations = new List<Declaration>();
        foreach (var tree in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = filesByTree[tree];
            if (!request.IsMapped(tree.FilePath))
            {
                continue;
            }

            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot(cancellationToken);
            Collect(model, root, file, request.ProjectName, declarations);
        }

        var ids = new List<string>(declarations.Count);
        foreach (var declaration in declarations)
        {
            ids.Add(declaration.Id);
        }

        var nameIndex = _symbolEdges.BuildNameIndex(ids);
        var projectAssemblies = new List<string>(request.ProjectReferenceAssemblies);
        projectAssemblies.Sort(StringComparer.OrdinalIgnoreCase);
        var knownIds = new HashSet<string>(ids, StringComparer.Ordinal);
        var dependencies = new List<DeclarationEdges>(declarations.Count);
        foreach (var declaration in declarations)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            _symbolEdges.CollectReferences(declaration.Syntax, declaration.Model, nameIndex, projectAssemblies, found);

            // A <see cref="..."/> is a statement about the code as binding cannot see it: the text names
            // a declaration a reader has to open next, even when no identifier of the body does.
            foreach (var reference in declaration.Documentation.References)
            {
                if (IsDocumentedEdge(declaration.Model.Compilation, reference, knownIds, projectAssemblies))
                {
                    found.Add(reference);
                }
            }

            found.Remove(declaration.Id);

            // The scan already dropped a symbol of a framework or a package assembly, so every id
            // that is left belongs either to this project or to one of its project references.
            var kept = new List<string>(found);
            kept.Sort(StringComparer.Ordinal);
            dependencies.Add(new DeclarationEdges(declaration, kept.ToArray()));
        }

        var users = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var pair in dependencies)
        {
            foreach (var dependency in pair.Dependencies)
            {
                HashSet<string> set;
                if (!users.TryGetValue(dependency, out set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    users[dependency] = set;
                }

                set.Add(pair.Declaration.Id);
            }
        }

        // A partial type is declared once per file and every part carries one documentation id, so the
        // map held one row per file: a real solution had 206 rows more than declarations, and every
        // count a reader made from the map was wrong. The parts are one declaration, and its row names
        // every place they are written.
        var merged = new Dictionary<string, MergedDeclaration>(StringComparer.Ordinal);
        var order = new List<string>(declarations.Count);
        foreach (var pair in dependencies)
        {
            var id = pair.Declaration.Id;
            MergedDeclaration group;
            if (!merged.TryGetValue(id, out group))
            {
                group = new MergedDeclaration(pair.Declaration);
                merged[id] = group;
                order.Add(id);
            }
            else
            {
                group.Add(pair.Declaration);
            }

            group.AddDependencies(pair.Dependencies);
        }

        foreach (var id in order)
        {
            var group = merged[id];
            var builder = group.Builder;
            foreach (var dependency in group.Dependencies)
            {
                builder.AddDependency(dependency);
            }

            if (!request.Compact)
            {
                HashSet<string> set;
                if (users.TryGetValue(id, out set))
                {
                    foreach (var user in set)
                    {
                        builder.AddUsedBy(user);
                    }
                }
            }

            // The comment of one part describes the type; a later part without one must not erase it.
            builder.Documentation = group.MergedDocumentation();

            var entry = builder.Build(group.MergedText());
            entry.Spans = group.Spans();
            result.Symbols.Add(entry);
        }

        foreach (var card in _fileCards.Build(request, FileSymbols(declarations), file => TextOf(texts, file), cancellationToken))
        {
            result.Files.Add(card);
        }

        // A design-time compilation is the code as it is being typed and is wrong on purpose; only a
        // real one reports its errors, and even then the map of what parses is written.
        if (!request.DesignTime)
        {
            foreach (var diagnostic in compilation.GetDiagnostics(cancellationToken))
            {
                if (diagnostic.Severity == DiagnosticSeverity.Error)
                {
                    result.Diagnostics.Add(diagnostic.Id + ": " + diagnostic.GetMessage(CultureInfo.InvariantCulture));
                }
            }
        }

        result.Diagnostics.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// True when a documentation reference points at a declaration of the map or of a project
    /// reference. A cref may name a framework type, a package type or nothing at all; an edge to such
    /// a declaration would only make the map claim a neighbour it cannot describe.
    /// </summary>
    private bool IsDocumentedEdge(
        Compilation compilation,
        string id,
        HashSet<string> knownIds,
        IReadOnlyCollection<string> projectAssemblies)
    {
        if (knownIds.Contains(id))
        {
            return true;
        }

        if (projectAssemblies.Count == 0 || id.Length < 3 || id[0] == '!')
        {
            return false;
        }

        var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(id, compilation);
        var assembly = symbol?.OriginalDefinition.ContainingAssembly?.Name;
        if (string.IsNullOrEmpty(assembly))
        {
            return false;
        }

        foreach (var name in projectAssemblies)
        {
            if (string.Equals(name, assembly, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private string? TextOf(IReadOnlyDictionary<string, string> texts, string path)
    {
        string text;
        return texts.TryGetValue(_paths.Canonicalize(path), out text) ? text : null;
    }

    public string? TextOf(Compilation compilation, string path)
    {
        var canonical = _paths.Canonicalize(path);
        foreach (var tree in compilation.SyntaxTrees)
        {
            if (string.Equals(_paths.Canonicalize(tree.FilePath), canonical, StringComparison.OrdinalIgnoreCase))
            {
                return tree.GetText().ToString();
            }
        }

        return null;
    }

    public List<string> DeclarationIds(Compilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        var declarations = new List<Declaration>();
        Collect(
            compilation.GetSemanticModel(tree),
            tree.GetRoot(cancellationToken),
            _paths.Normalize(tree.FilePath),
            compilation.AssemblyName ?? string.Empty,
            declarations);

        var ids = new List<string>(declarations.Count);
        foreach (var declaration in declarations)
        {
            ids.Add(declaration.Id);
        }

        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    private List<FileSymbolInfo> FileSymbols(IEnumerable<Declaration> declarations)
    {
        var result = new List<FileSymbolInfo>();
        foreach (var declaration in declarations)
        {
            var accessibility = declaration.Symbol.DeclaredAccessibility;
            var exported = accessibility == Accessibility.Public
                           || accessibility == Accessibility.Protected
                           || accessibility == Accessibility.ProtectedOrInternal;
            result.Add(new FileSymbolInfo(
                declaration.Builder.File,
                declaration.Documentation.Summary,
                declaration.Symbol is INamedTypeSymbol,
                exported));
        }

        return result;
    }

    private void Collect(
        SemanticModel model,
        SyntaxNode root,
        string relativePath,
        string project,
        List<Declaration> declarations)
    {
        // Namespaces nest arbitrarily; walk them iteratively so a deeply nested file does not
        // exhaust the stack of the compiler process.
        var queue = new Queue<SyntaxNode>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            BaseNamespaceDeclarationSyntax? namespaceDeclaration = null;
            switch (node)
            {
                case CompilationUnitSyntax unit:
                    // Roslyn gives top-level statements a synthesized Program type.
                    if (unit.Members.Any(member => member is GlobalStatementSyntax)
                        && model.Compilation.GetEntryPoint(default) is { } entry
                        && entry.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == unit.SyntaxTree))
                        Add(model, unit, entry.ContainingType, relativePath, project, declarations);
                    foreach (var member in unit.Members)
                    {
                        queue.Enqueue(member);
                    }

                    break;
                case BaseNamespaceDeclarationSyntax @namespace:
                    namespaceDeclaration = @namespace;
                    break;
                case BaseTypeDeclarationSyntax type:
                    AddType(model, type, relativePath, project, declarations);
                    break;
                case DelegateDeclarationSyntax @delegate:
                    Add(model, @delegate, model.GetDeclaredSymbol(@delegate), relativePath, project, declarations);
                    break;
            }

            if (namespaceDeclaration != null)
            {
                foreach (var member in namespaceDeclaration.Members)
                {
                    queue.Enqueue(member);
                }
            }
        }
    }

    private void AddType(
        SemanticModel model,
        BaseTypeDeclarationSyntax syntax,
        string relativePath,
        string project,
        List<Declaration> declarations)
    {
        Add(model, syntax, model.GetDeclaredSymbol(syntax), relativePath, project, declarations);

        var members = new List<SyntaxNode>();
        var container = syntax as TypeDeclarationSyntax;
        if (container != null)
        {
            foreach (var member in container.Members)
            {
                members.Add(member);
            }
        }
        else
        {
            var enumDeclaration = syntax as EnumDeclarationSyntax;
            if (enumDeclaration != null)
            {
                foreach (var member in enumDeclaration.Members)
                {
                    members.Add(member);
                }
            }
        }

        members.Sort((left, right) => left.SpanStart.CompareTo(right.SpanStart));
        foreach (var member in members)
        {
            switch (member)
            {
                case BaseTypeDeclarationSyntax nested:
                    AddType(model, nested, relativePath, project, declarations);
                    break;
                case FieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                    {
                        Add(model, field, model.GetDeclaredSymbol(variable), relativePath, project, declarations);
                    }

                    break;
                case EventFieldDeclarationSyntax eventField:
                    foreach (var variable in eventField.Declaration.Variables)
                    {
                        Add(model, eventField, model.GetDeclaredSymbol(variable), relativePath, project, declarations);
                    }

                    break;
                case EnumMemberDeclarationSyntax enumMember:
                    Add(model, enumMember, model.GetDeclaredSymbol(enumMember), relativePath, project, declarations);
                    break;
                case MethodDeclarationSyntax method:
                    Add(model, method, model.GetDeclaredSymbol(method), relativePath, project, declarations);
                    break;
                case ConstructorDeclarationSyntax constructor:
                    Add(model, constructor, model.GetDeclaredSymbol(constructor), relativePath, project, declarations);
                    break;
                case PropertyDeclarationSyntax property:
                    Add(model, property, model.GetDeclaredSymbol(property), relativePath, project, declarations);
                    break;
                case EventDeclarationSyntax @event:
                    Add(model, @event, model.GetDeclaredSymbol(@event), relativePath, project, declarations);
                    break;
                case OperatorDeclarationSyntax @operator:
                    Add(model, @operator, model.GetDeclaredSymbol(@operator), relativePath, project, declarations);
                    break;
                case ConversionOperatorDeclarationSyntax conversion:
                    Add(model, conversion, model.GetDeclaredSymbol(conversion), relativePath, project, declarations);
                    break;
                case IndexerDeclarationSyntax indexer:
                    Add(model, indexer, model.GetDeclaredSymbol(indexer), relativePath, project, declarations);
                    break;
            }
        }
    }

    private void Add(
        SemanticModel model,
        SyntaxNode syntax,
        ISymbol? symbol,
        string relativePath,
        string project,
        List<Declaration> declarations)
    {
        if (symbol == null || symbol.DeclaredAccessibility == Accessibility.NotApplicable)
        {
            return;
        }

        var id = DocumentationCommentId.CreateDeclarationId(symbol);
        if (string.IsNullOrEmpty(id))
        {
            return;
        }

        var lineSpan = syntax.GetLocation().GetLineSpan();
        var span = string.Format(
            CultureInfo.InvariantCulture,
            "{0}:{1}-{2}:{3}",
            lineSpan.StartLinePosition.Line + 1,
            lineSpan.StartLinePosition.Character + 1,
            lineSpan.EndLinePosition.Line + 1,
            lineSpan.EndLinePosition.Character + 1);

        var documentation = _documentationReader.Read(symbol, model.Compilation, CancellationToken.None);
        var builder = new SymbolEntryBuilder(_hashing, id!, _symbolFormat.KindOf(symbol), relativePath, project)
        {
            Name = symbol.Name,
            Namespace = _symbolFormat.NamespaceOf(symbol),
            Signature = _symbolFormat.Compact(symbol),
            Accessibility = _symbolFormat.AccessibilityOf(symbol.DeclaredAccessibility),
            Span = span,
            Documentation = documentation.Render(),
            IsObsolete = IsObsolete(symbol)
        };

        declarations.Add(new Declaration(builder, symbol, syntax, model, syntax.ToFullString(), documentation));
    }

    private bool IsObsolete(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            var attributeClass = attribute.AttributeClass;
            if (attributeClass != null && attributeClass.ToDisplayString() == "System.ObsoleteAttribute")
            {
                return true;
            }
        }

        return false;
    }

    internal sealed class Declaration
    {
        public Declaration(SymbolEntryBuilder builder, ISymbol symbol, SyntaxNode syntax, SemanticModel model, string text, DocumentationInfo documentation)
        {
            Builder = builder;
            Symbol = symbol;
            Syntax = syntax;
            Model = model;
            Text = text;
            Documentation = documentation;
        }

        public string Id => Builder.Id;

        public SymbolEntryBuilder Builder { get; }

        public ISymbol Symbol { get; }

        public SyntaxNode Syntax { get; }

        public SemanticModel Model { get; }

        /// <summary>The declaration text, hashed so a change is visible without a full diff.</summary>
        public string Text { get; }

        /// <summary>The comment of the declaration, which also names the declarations a reader may follow.</summary>
        public DocumentationInfo Documentation { get; }
    }

    /// <summary>One declaration and the ids it refers to, before the parts of a type are merged.</summary>
    private sealed class DeclarationEdges
    {
        public DeclarationEdges(Declaration declaration, string[] dependencies)
        {
            Declaration = declaration;
            Dependencies = dependencies;
        }

        public Declaration Declaration { get; }

        public string[] Dependencies { get; }
    }

    /// <summary>
    /// Every part of one declaration. A <c>partial</c> type is written in several files under one
    /// documentation id, and a reader counts declarations, not files.
    /// </summary>
    private sealed class MergedDeclaration
    {
        private readonly List<Declaration> _parts = new List<Declaration>();
        private readonly HashSet<string> _dependencies = new HashSet<string>(StringComparer.Ordinal);

        public MergedDeclaration(Declaration first)
        {
            Builder = first.Builder;
            _parts.Add(first);
        }

        public SymbolEntryBuilder Builder { get; }

        /// <summary>The ids the parts refer to, as one sorted array.</summary>
        public List<string> Dependencies
        {
            get
            {
                var list = new List<string>(_dependencies);
                list.Sort(StringComparer.Ordinal);
                return list;
            }
        }

        public void Add(Declaration part) => _parts.Add(part);

        public void AddDependencies(IEnumerable<string> dependencies)
        {
            foreach (var dependency in dependencies)
            {
                _dependencies.Add(dependency);
            }
        }

        /// <summary>Every place the declaration is written, in the order the parts came.</summary>
        public string[] Spans()
        {
            var spans = new string[_parts.Count];
            for (var i = 0; i < _parts.Count; i++)
            {
                spans[i] = _parts[i].Builder.Span;
            }

            return spans;
        }

        /// <summary>The comment of the first part that carries one, so a later part cannot erase it.</summary>
        public string MergedDocumentation()
        {
            foreach (var part in _parts)
            {
                if (part.Documentation.Render().Length > 0)
                {
                    return part.Documentation.Render();
                }
            }

            return string.Empty;
        }

        /// <summary>The text of every part: the hash of a declaration covers all of them.</summary>
        public string MergedText()
        {
            var builder = new StringBuilder();
            foreach (var part in _parts)
            {
                builder.Append(part.Text);
            }

            return builder.ToString();
        }
    }
}
