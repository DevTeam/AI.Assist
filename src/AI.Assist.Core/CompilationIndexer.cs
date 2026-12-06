using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using AI.Assist.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AI.Assist.Core;

/// <summary>
/// Extracts the map of one project from a Roslyn compilation. The extraction knows nothing about how
/// the compilation was obtained, so the MSBuild task (which builds one from a file list) and the
/// source generator (which is handed the real one of the IDE) describe a project the same way. That is
/// what makes the two paths interchangeable: a map written during a design-time build is the map the
/// task would have written.
/// </summary>
public sealed class CompilationIndexer
{
    /// <summary>The suffixes assigned to a compilation whose assembly has no version; a map never carries one.</summary>
    public const string DefaultGeneratorVersion = "0.0.0";

    /// <summary>
    /// Indexes a compilation. <paramref name="request"/> supplies the project identity, the paths and
    /// the role; its source and reference lists are not read, because the compilation is the truth.
    /// </summary>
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
            var path = MapPaths.Canonicalize(tree.FilePath);
            if (path.Length > 0)
            {
                texts[path] = tree.GetText(cancellationToken).ToString();
            }
        }

        var result = Index(compilation, request, texts, cancellationToken);
        result.Fingerprint = new FingerprintBuilder().Build(request, file => TextOf(texts, file));
        return result;
    }

    /// <summary>Indexes the compilation, taking the text of a source from <paramref name="texts"/>.</summary>
    public IndexResult Index(
        Compilation compilation,
        IndexRequest request,
        IReadOnlyDictionary<string, string> texts,
        CancellationToken cancellationToken)
    {
        var result = new IndexResult
        {
            Project = request.ProjectName,
            ProjectPath = MapPaths.Normalize(request.ProjectPath),
            Role = request.Role
        };

        var baseDirectory = MapPaths.TrimTrailingSlash(request.BaseDirectory);

        // The trees of a compilation may arrive in any order, and the map must not depend on it.
        var ordered = new List<SyntaxTree>(compilation.SyntaxTrees);
        ordered.Sort((left, right) => string.CompareOrdinal(left.FilePath, right.FilePath));

        var filesByTree = new Dictionary<SyntaxTree, string>();
        foreach (var tree in ordered)
        {
            filesByTree[tree] = MapPaths.Relative(baseDirectory, tree.FilePath);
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

        var nameIndex = SymbolEdges.BuildNameIndex(ids);
        var projectAssemblies = new List<string>(request.ProjectReferenceAssemblies);
        projectAssemblies.Sort(StringComparer.OrdinalIgnoreCase);
        var knownIds = new HashSet<string>(ids, StringComparer.Ordinal);
        var dependencies = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var declaration in declarations)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            SymbolEdges.CollectReferences(declaration.Syntax, declaration.Model, nameIndex, projectAssemblies, found);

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
            dependencies[declaration.Id] = kept.ToArray();
        }

        var users = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var pair in dependencies)
        {
            foreach (var dependency in pair.Value)
            {
                HashSet<string> set;
                if (!users.TryGetValue(dependency, out set))
                {
                    set = new HashSet<string>(StringComparer.Ordinal);
                    users[dependency] = set;
                }

                set.Add(pair.Key);
            }
        }

        foreach (var declaration in declarations)
        {
            var builder = declaration.Builder;
            foreach (var dependency in dependencies[declaration.Id])
            {
                builder.AddDependency(dependency);
            }

            if (!request.Compact)
            {
                HashSet<string> set;
                if (users.TryGetValue(declaration.Id, out set))
                {
                    foreach (var user in set)
                    {
                        builder.AddUsedBy(user);
                    }
                }
            }

            result.Symbols.Add(builder.Build(declaration.Text));
        }

        foreach (var card in FileCards.Build(request, FileSymbols(declarations), file => TextOf(texts, file), cancellationToken))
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
    private static bool IsDocumentedEdge(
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

    /// <summary>The text of a source the compilation holds, or <c>null</c> for a file it does not.</summary>
    private static string? TextOf(IReadOnlyDictionary<string, string> texts, string path)
    {
        string text;
        return texts.TryGetValue(MapPaths.Canonicalize(path), out text) ? text : null;
    }

    /// <summary>The documentation ids of the declarations of one syntax tree, ordered by ordinal.</summary>
    public static List<string> DeclarationIds(Compilation compilation, SyntaxTree tree, CancellationToken cancellationToken)
    {
        var declarations = new List<Declaration>();
        Collect(compilation.GetSemanticModel(tree), tree.GetRoot(cancellationToken), MapPaths.Normalize(tree.FilePath), compilation.AssemblyName ?? string.Empty, declarations);

        var ids = new List<string>(declarations.Count);
        foreach (var declaration in declarations)
        {
            ids.Add(declaration.Id);
        }

        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    private static List<FileSymbolInfo> FileSymbols(IEnumerable<Declaration> declarations)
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

    private static void Collect(SemanticModel model, SyntaxNode root, string relativePath, string project, List<Declaration> declarations)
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

    private static void AddType(SemanticModel model, BaseTypeDeclarationSyntax syntax, string relativePath, string project, List<Declaration> declarations)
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

    private static void Add(SemanticModel model, SyntaxNode syntax, ISymbol? symbol, string relativePath, string project, List<Declaration> declarations)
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

        var documentation = DocumentationReader.Read(symbol, model.Compilation, CancellationToken.None);
        var builder = new SymbolEntryBuilder(id!, SymbolFormat.KindOf(symbol), relativePath, project)
        {
            Name = symbol.Name,
            Namespace = NamespaceOf(symbol),
            Signature = Compact(SymbolFormat.Signature, symbol),
            Accessibility = AccessibilityText(symbol.DeclaredAccessibility),
            Span = span,
            Documentation = documentation.Render(),
            IsObsolete = IsObsolete(symbol)
        };

        declarations.Add(new Declaration(builder, symbol, syntax, model, syntax.ToFullString(), documentation));
    }

    private static bool IsObsolete(ISymbol symbol)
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

    private static string NamespaceOf(ISymbol symbol)
    {
        var container = symbol.ContainingNamespace;
        if (container == null || container.IsGlobalNamespace)
        {
            return string.Empty;
        }

        return container.ToDisplayString();
    }

    private static string Compact(SymbolDisplayFormat format, ISymbol symbol)
    {
        var text = symbol.ToDisplayString(format);
        var builder = new StringBuilder(text.Length);
        var space = false;
        foreach (var symbolChar in text)
        {
            if (char.IsWhiteSpace(symbolChar))
            {
                space = true;
                continue;
            }

            if (space && builder.Length > 0)
            {
                builder.Append(' ');
            }

            space = false;
            builder.Append(symbolChar);
        }

        return builder.ToString();
    }

    public static string AccessibilityText(Accessibility accessibility)
    {
        switch (accessibility)
        {
            case Accessibility.Public:
                return "public";
            case Accessibility.Internal:
                return "internal";
            case Accessibility.Protected:
                return "protected";
            case Accessibility.ProtectedOrInternal:
                return "protected internal";
            case Accessibility.ProtectedAndInternal:
                return "private protected";
            case Accessibility.Private:
                return "private";
            default:
                return "public";
        }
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
}

/// <summary>Turns a configured language version name into the Roslyn enum value.</summary>
public static class LanguageVersionEx
{
    public static LanguageVersion Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return LanguageVersion.Latest;
        }

        var normalized = value!.Trim();
        if (normalized.StartsWith("C#", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.Substring(2).Trim();
        }

        if (normalized.StartsWith("ISO-", StringComparison.OrdinalIgnoreCase))
        {
            return LanguageVersion.Default;
        }

        // "11.0" and "11" both name C# 11. A newer number than the Roslyn build knows falls back to
        // the newest version, which is the behaviour of the compiler property itself.
        var numeric = normalized.Replace(".", string.Empty);
        int major;
        if (int.TryParse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture, out major))
        {
            var name = "CSharp" + major.ToString(CultureInfo.InvariantCulture);
            LanguageVersion version;
            if (Enum.TryParse(name, true, out version))
            {
                return version;
            }

            return LanguageVersion.Latest;
        }

        LanguageVersion parsed;
        if (Enum.TryParse(normalized, true, out parsed))
        {
            return parsed;
        }

        return LanguageVersion.Latest;
    }
}
