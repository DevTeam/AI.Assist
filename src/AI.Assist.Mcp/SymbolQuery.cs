using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.Encodings.Web;
using System.Text.Json;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AI.Assist.Mcp;

/// <summary>
/// Answers questions about the declarations of the projects a session holds.
/// </summary>
/// <remarks>
/// The card of a declaration is produced by the extractor of the map, with the request the compilation
/// was built from. That is the point: an answer of a session names a declaration by the same
/// documentation id, spells its signature the same way and points at the same span as a line of
/// <c>symbols.ndjson</c>, so a caller can compare the two without translating one into the other.
/// </remarks>
public sealed class SymbolQuery : ISymbolQuery
{
    private readonly IServices _services;
    private readonly IWorkspaceSession _session;
    private readonly IMapIndex _map;
    private readonly IResponseBudget _budget;
    private readonly ISemanticModels _models;
    private readonly Dictionary<string, (int Generation, SymbolInfo Card)> _locals = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, IndexResult> _indexes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The shape a record is measured in: the same one the tool serializes the answer with.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public SymbolQuery(
        IServices services,
        IWorkspaceSession session,
        IMapIndex map,
        IResponseBudget? budget = null,
        ISemanticModels? models = null)
    {
        _services = services;
        _session = session;
        _map = map;
        _models = models ?? new SemanticModels();

        // A caller that does not care about the budget still gets one: an answer that could grow without
        // a bound is the defect this parameter exists to remove.
        _budget = budget ?? new ResponseBudget(ResponseBudget.Default);
    }

    public SymbolSearchResult Find(
        string query,
        int limit,
        string? cursor = null,
        bool inDocumentation = false,
        CancellationToken cancellationToken = default)
    {
        var result = new SymbolSearchResult
        {
            Root = _session.Root,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return _session.MapFallback
                ? FindInMap(query, limit, cursor, inDocumentation)
                : Refuse(result, "No project of this session is loaded, so no declaration is held. Call session_load first.");
        }

        var found = new List<SymbolEntry>();
        var searched = new List<string>();
        foreach (var project in projects)
        {
            var index = IndexOf(project, cancellationToken);
            if (index == null)
            {
                continue;
            }

            searched.Add(project.Project);
            foreach (var symbol in index.Symbols)
            {
                if (Matches(symbol, query, inDocumentation))
                {
                    found.Add(symbol);
                }
            }
        }

        found.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        result.Searched = searched.ToArray();
        return Mark(
            projects,
            Page(
                result,
                found.Select(entry => (entry.Id, Info: (object)ToInfo(entry))).ToList(),
                limit,
                cursor,
                (answer, page) => answer.Symbols = page.Cast<SymbolInfo>().ToArray()));
    }

    public SymbolCardResult Get(string id, CancellationToken cancellationToken = default)
    {
        var result = new SymbolCardResult
        {
            Root = _session.Root,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (id.StartsWith("local:", StringComparison.Ordinal))
        {
            lock (_gate)
            {
                if (_locals.TryGetValue(id, out var cached) && cached.Generation == _session.Generation)
                    result.Symbol = cached.Card;
                else result.Reason = "Unknown or expired local. Call symbol_at in the current session.";
            }
            return Mark(projects, result);
        }
        foreach (var project in projects)
        {
            var index = IndexOf(project, cancellationToken);
            if (index == null)
            {
                continue;
            }

            foreach (var symbol in index.Symbols)
            {
                if (string.Equals(symbol.Id, id, StringComparison.Ordinal))
                {
                    result.Symbol = ToInfo(symbol);
                    var declared = DocumentationCommentId.GetFirstSymbolForDeclarationId(id, project.Compilation!);
                    if (declared != null)
                        result.Symbol.Declarations.AddRange(ToCard(declared, project, cancellationToken).Declarations);
                    return Mark(projects, result);
                }
            }
        }

        // Not held by a compilation: the map of the last build may still describe it, and a caller
        // that gets the card should be told which level it came from. A server that may not fall back
        // refuses instead, because a card of older code reads like a card of the code in front of the
        // reader.
        if (_session.MapFallback)
        {
            foreach (var symbol in _map.Symbols)
            {
                if (string.Equals(symbol.Id, id, StringComparison.Ordinal))
                {
                    result.Symbol = ToInfo(symbol);
                    result.Tier = SessionTiers.Map;
                    result.Reason = "Answered from the map of the last build: the code as it is now is not compiled, so a "
                                    + "signature or a span may have changed. Call session_load to describe the current code.";
                    return Mark(Array.Empty<LoadedProject>(), result);
                }
            }
        }

        if (!_session.MapFallback)
        {
            return Refuse(
                result,
                "No loaded project declares " + id + ", so this session holds no card for it. Search with "
                + "find_symbol after loading its project.");
        }

        result.Tier = SessionTiers.Map;
        result.Reason = "No declaration with the id " + id + " is held by this session: neither a loaded project nor "
                        + "the map describes it.";
        return Mark(projects, result);
    }

    public ReferenceResult References(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var result = new ReferenceResult
        {
            Root = _session.Root,
            Id = id,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return _session.MapFallback
                ? ReferencesFromMap(id, limit, cursor)
                : Refuse(
                    result,
                    "No project of this session is loaded, so nothing is known about the uses of " + id
                    + ". Call session_load first.");
        }

        var target = Resolve(id, projects);
        if (target == null)
        {
            // The declaration is not held by this session: the answer says so instead of claiming the
            // declaration has no uses, which is a different and much stronger statement. A server that
            // may not fall back to the map refuses such a question with the flag named in the reason.
            var reason = "The declaration " + id + " belongs to no project this session loaded, so its uses are unknown.";
            if (!_session.MapFallback)
            {
                return Refuse(result, reason);
            }

            result.Tier = SessionTiers.Map;
            result.Reason = reason;
            return Mark(projects, result);
        }

        result.Signature = _services.SymbolFormat.Compact(target);

        var found = new List<ReferenceLocation>();
        foreach (var project in projects)
        {
            found.AddRange(CollectIn(project, id));
        }

        found.Sort(CompareLocations);

        result.Count = found.Count;
        return Mark(
            projects,
            Page(
                result,
                found.Select(location => (Key(location), Info: (object)location)).ToList(),
                limit,
                cursor,
                (answer, page) => answer.References = page.Cast<ReferenceLocation>().ToArray()));
    }

    /// <summary>The order of two uses: by file, then by position in it.</summary>
    private static int CompareLocations(ReferenceLocation left, ReferenceLocation right)
    {
        var byFile = string.CompareOrdinal(left.File, right.File);
        return byFile != 0 ? byFile : string.CompareOrdinal(left.At, right.At);
    }

    /// <summary>
    /// The key a cursor of a use names. A file and a position identify a use within one answer, which
    /// is what continuing an answer needs; the declaration it sits in is not part of the key, because
    /// one declaration may hold two uses on one line.
    /// </summary>
    private static string Key(ReferenceLocation location) => location.File + "|" + location.At;

    /// <summary>
    /// One page of a list answer, starting after the record the cursor names. A cursor that names no
    /// record of this answer starts the answer again rather than failing: a caller whose code changed
    /// between two calls gets a readable set of records and a fresh cursor, not an error.
    /// </summary>
    private T Page<T>(
        T result,
        List<(string Key, object Info)> records,
        int limit,
        string? cursor,
        Action<T, List<object>> assign)
        where T : IPagedResult
    {
        var start = 0;
        if (!string.IsNullOrEmpty(cursor))
        {
            for (var i = 0; i < records.Count; i++)
            {
                if (string.Equals(records[i].Key, cursor, StringComparison.Ordinal))
                {
                    start = i + 1;
                    break;
                }
            }
        }

        var page = new List<object>();
        var keys = new List<string>();
        var cutByBudget = false;
        for (var i = start; i < records.Count && page.Count < limit; i++)
        {
            page.Add(records[i].Info);
            keys.Add(records[i].Key);

            // The budget bounds the text of the whole answer, so the envelope around the records is
            // measured with them: records that sum to the budget on their own still exceed it once the
            // answer is serialized. The flags a continued answer carries are part of that text as well,
            // so the candidate is measured with them set the way the answer would carry them.
            assign(result, page);
            var more = start + page.Count < records.Count;
            result.Truncated = more;
            result.CutBy = more ? "budget" : string.Empty;
            result.NextCursor = more ? keys[keys.Count - 1] : null;
            if (TextLength(result) <= _budget.Characters)
            {
                continue;
            }

            if (page.Count == 1)
            {
                // The first record always fits: an answer that held nothing because its one record was
                // long would have no way to say what its text is.
                cutByBudget = records.Count > start + 1;
                break;
            }

            page.RemoveAt(page.Count - 1);
            keys.RemoveAt(keys.Count - 1);
            assign(result, page);
            cutByBudget = true;
            break;
        }

        assign(result, page);

        var truncated = start + page.Count < records.Count;
        result.Truncated = truncated;
        result.CutBy = !truncated ? string.Empty : cutByBudget ? "budget" : "count";
        result.NextCursor = truncated && page.Count > 0 ? keys[keys.Count - 1] : null;

        return result;
    }

    /// <summary>
    /// The characters of one answer as the client receives them: the whole serialized answer, envelope
    /// included, in the shape the tool writes it.
    /// </summary>
    private static int TextLength<T>(T answer) => JsonSerializer.Serialize(answer, Json).Length;

    /// <summary>
    /// What one record costs in the answer: the characters of its JSON, which is what the client
    /// receives. A record that costs nothing to measure would let a page exceed the budget it was cut
    /// by, so every answer shape is measured through the same serializer that writes it.
    /// </summary>
    private static int Measure(object? record) =>
        record == null ? 0 : JsonSerializer.Serialize(record, Json).Length;

    /// <summary>
    /// The declaration at a position of a loaded file. The member under the position wins, and the
    /// member that contains it is reported beside it: a caller with a caret in a method body wants the
    /// method, and a caller on a call inside it wants the call.
    /// </summary>
    public SymbolCardResult At(string file, int line, int column, CancellationToken cancellationToken = default)
    {
        var result = new SymbolCardResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            if (!_session.MapFallback)
            {
                return Refuse(
                    result,
                    "No project of this session is loaded, so no position can be resolved: a binding exists only "
                    + "in a compilation. Call session_load first.");
            }

            result.Tier = SessionTiers.Map;
            result.Reason = "No project of this session is loaded, so no position can be resolved. A map holds "
                            + "spans and not the syntax they point into: call session_load first.";
            return Mark(projects, result);
        }

        if (line <= 0 || column <= 0)
        {
            throw new ArgumentException("A line and a column of a position are 1-based and positive.");
        }

        foreach (var project in projects)
        {
            var compilation = project.Compilation!;
            var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (!string.Equals(_services.Paths.Relative(baseDirectory, tree.FilePath), file, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(tree.FilePath, file, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = tree.GetText();
                if (line > text.Lines.Count || column > text.Lines[line - 1].Span.Length + 1)
                {
                    result.Reason = "Position outside the file. Lines and columns are 1-based.";
                    return Mark(projects, result);
                }

                var position = text.Lines[line - 1].Start + Math.Min(column - 1, text.Lines[line - 1].Span.Length);
                var model = _models.Get(compilation, tree);
                var token = tree.GetRoot().FindToken(position);
                var node = token.Parent;
                if (node == null)
                {
                    continue;
                }

                result.File = _services.Paths.Relative(baseDirectory, tree.FilePath);
                result.At = line.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + ":" + column.ToString(System.Globalization.CultureInfo.InvariantCulture);
                result.Text = text.Lines[line - 1].ToString().Trim();

                var bound = model.GetDeclaredSymbol(node, cancellationToken) ?? model.GetSymbolInfo(node, cancellationToken).Symbol;
                if (bound is ILocalSymbol or IParameterSymbol && bound.Locations.FirstOrDefault() is { IsInSource: true } source)
                {
                    var location = source.GetLineSpan();
                    var card = new SymbolInfo
                    {
                        Id = "local:" + Guid.NewGuid().ToString("N"), Name = bound.Name,
                        Project = project.Project, Kind = bound.Kind.ToString(), Signature = bound.ToDisplayString(),
                        File = _services.Paths.Relative(baseDirectory, location.Path), Span = ToSpan(location)
                    };
                    card.Declarations.Add(new DeclarationLocation(card.File, card.Span));
                    lock (_gate)
                    {
                        if (_locals.Count >= 512) _locals.Remove(_locals.Keys.First());
                        _locals[card.Id] = (_session.Generation, card);
                    }
                    result.Symbol = card;
                    result.Enclosing = ToCard(bound.ContainingSymbol, project, cancellationToken);
                    return Mark(projects, result);
                }
                var member = Declaration(node, model);
                if (member == null && node.AncestorsAndSelf().Any(part => part is GlobalStatementSyntax))
                    member = compilation.GetEntryPoint(cancellationToken)?.ContainingType;
                var enclosing = member == null ? null : Enclosing(member, model);
                result.Symbol = member == null ? null : ToCard(member, project, cancellationToken);
                result.Enclosing = enclosing == null ? null : ToCard(enclosing, project, cancellationToken);

                if (member == null)
                {
                    result.Reason = "The position is in no declaration of " + result.File + ": it lies in code "
                                    + "that declares nothing, such as a using directive or a comment.";
                }

                return Mark(projects, result);
            }
        }

        result.Reason = "No loaded project compiles a file named '" + file + "'. The answer names no declaration "
                        + "rather than guessing one from a similar path.";
        return Mark(projects, result);
    }

    /// <summary>
    /// The declarations of one file in the order they are written. It reads the syntax the session
    /// compiled and not the map, so every part of a <c>partial</c> type is listed in the file that
    /// holds it, and the depth of a member is the shape of the file a reader is about to open.
    /// </summary>
    public OutlineResult Outline(string file, int limit, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var result = new OutlineResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return _session.MapFallback
                ? OutlineFromMap(result, limit, cursor)
                : Refuse(
                    result,
                    "No project of this session is loaded, so no declaration of the file is held. Call "
                    + "session_load first.");
        }

        foreach (var project in projects)
        {
            var compilation = project.Compilation!;
            var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (!string.Equals(_services.Paths.Relative(baseDirectory, tree.FilePath), result.File, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(tree.FilePath, result.File, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.File = _services.Paths.Relative(baseDirectory, tree.FilePath);
                result.Project = project.Project;
                var model = _models.Get(compilation, tree);
                var entries = new List<OutlineEntry>();
                var root = tree.GetRoot();
                if (root is CompilationUnitSyntax unit)
                {
                    if (unit.Members.OfType<GlobalStatementSyntax>().Any()
                        && compilation.GetEntryPoint(cancellationToken) is { } entry
                        && entry.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == tree))
                    {
                        entries.Add(new OutlineEntry
                        {
                            Name = entry.ContainingType.Name, Kind = "class", Signature = "Program (top-level statements)",
                            Id = DocumentationCommentId.CreateDeclarationId(entry.ContainingType) ?? string.Empty,
                            Span = ToSpan(unit.GetLocation().GetLineSpan())
                        });
                    }
                    Members(unit.Members, model, 0, string.Empty, entries, cancellationToken);
                }

                result.Count = entries.Count;
                return Mark(
                    projects,
                    Page(
                        result,
                        entries.Select(entry => (entry.Id + "|" + entry.Span, Info: (object)entry)).ToList(),
                        limit,
                        cursor,
                        (answer, page) => answer.Entries = page.Cast<OutlineEntry>().ToArray()));
            }
        }

        result.Reason = "No loaded project compiles a file named '" + result.File + "'. The answer names no declaration "
                        + "rather than guessing one from a similar path.";
        return Mark(projects, result);
    }

    /// <summary>
    /// The members of one body of a file: a compilation unit, a namespace or a type. A namespace is a
    /// container and not an entry, for the same reason <see cref="At"/> names none for it.
    /// </summary>
    private void Members(
        SyntaxList<MemberDeclarationSyntax> members,
        SemanticModel model,
        int depth,
        string container,
        List<OutlineEntry> entries,
        CancellationToken cancellationToken)
    {
        foreach (var member in members)
        {
            if (member is BaseNamespaceDeclarationSyntax @namespace)
            {
                Members(@namespace.Members, model, depth, container, entries, cancellationToken);
                continue;
            }

            // A field declares one member per variable, and the map counts them the same way: a card
            // per variable is what a reader of a file sees on the line.
            if (member is FieldDeclarationSyntax field)
            {
                foreach (var variable in field.Declaration.Variables)
                {
                    Add(
                        model.GetDeclaredSymbol(variable), model, depth, container, entries, cancellationToken);
                }

                continue;
            }

            if (member is EventFieldDeclarationSyntax eventField)
            {
                foreach (var variable in eventField.Declaration.Variables)
                {
                    Add(
                        model.GetDeclaredSymbol(variable), model, depth, container, entries, cancellationToken);
                }

                continue;
            }

            var symbol = model.GetDeclaredSymbol(member);
            var identity = Add(symbol, model, depth, container, entries, cancellationToken);

            if (member is TypeDeclarationSyntax type)
            {
                Members(type.Members, model, depth + 1, identity, entries, cancellationToken);
            }
            else if (member is EnumDeclarationSyntax @enum)
            {
                foreach (var value in @enum.Members)
                {
                    Add(
                        model.GetDeclaredSymbol(value), model, depth + 1, identity, entries, cancellationToken);
                }
            }
        }
    }

    /// <summary>
    /// Adds one declaration to an outline and returns its documentation id, so the members of a type
    /// name the type that holds them. A declaration without a source location in this file is skipped:
    /// an outline describes a file, not a compilation.
    /// </summary>
    private string Add(
        ISymbol? symbol,
        SemanticModel model,
        int depth,
        string container,
        List<OutlineEntry> entries,
        CancellationToken cancellationToken)
    {
        if (symbol == null)
        {
            return string.Empty;
        }

        var id = DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) ?? string.Empty;

        // A partial type has one declaration per file that writes it, and the first of them belongs to
        // another file: an outline takes the declaration of the tree it is describing, or it would omit
        // the declaration of the very file it was asked about.
        SyntaxNode? found = null;
        foreach (var candidate in DeclarationNodes(symbol))
        {
            if (string.Equals(candidate.SyntaxTree.FilePath, model.SyntaxTree.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                found = candidate;
                break;
            }

            if (found == null)
            {
                found = candidate;
            }
        }

        if (found == null)
        {
            return id;
        }

        var span = found.GetLocation().GetLineSpan();
        if (!string.Equals(span.Path, model.SyntaxTree.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return id;
        }

        entries.Add(new OutlineEntry
        {
            Id = id,
            Name = symbol.Name,
            Kind = _services.SymbolFormat.KindOf(symbol),
            Signature = _services.SymbolFormat.Compact(symbol),
            Span = ToSpan(span),
            Depth = depth,
            Container = container,
            Documentation = DescribeInOneSentence(symbol, model.Compilation, cancellationToken)
        });

        return id;
    }

    /// <summary>
    /// The outline of the level below a compilation. The map holds the span of each declaration and not
    /// its nesting, so every entry is at depth 0 and the answer says so instead of inventing a shape.
    /// </summary>
    private OutlineResult OutlineFromMap(OutlineResult result, int limit, string? cursor)
    {
        result.Tier = SessionTiers.Map;
        result.Reason = _map.Symbols.Count == 0
            ? _map.Reason + " A project can also be compiled: call session_load for the code as it is now."
            : "Answered from the map of the last build, which holds no nesting: every entry is reported at "
              + "depth 0. Call session_load for the shape of the file and for the code as it is now.";

        var entries = new List<OutlineEntry>();
        foreach (var symbol in _map.Symbols)
        {
            if (!string.Equals(symbol.File, result.File, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entries.Add(new OutlineEntry
            {
                Id = symbol.Id,
                Name = symbol.Name,
                Kind = symbol.Kind,
                Signature = symbol.Signature,
                Span = symbol.Span,
                Depth = 0,
                Documentation = _services.XmlDocumentation.Sentence(symbol.Documentation)
            });

            if (result.Project.Length == 0)
            {
                result.Project = symbol.Project;
            }
        }

        // The map orders its file by documentation id; a reader of an outline expects file order, and
        // the span of a declaration is the only position it carries.
        entries.Sort((left, right) => string.CompareOrdinal(left.Span, right.Span));
        result.Count = entries.Count;
        return Mark(
            Array.Empty<LoadedProject>(),
            Page(
                result,
                entries.Select(entry => (entry.Id + "|" + entry.Span, Info: (object)entry)).ToList(),
                limit,
                cursor,
                (answer, page) => answer.Entries = page.Cast<OutlineEntry>().ToArray()));
    }

    /// <summary>The innermost declaration the node belongs to, or <c>null</c> when it belongs to none.</summary>
    private static ISymbol? Declaration(SyntaxNode node, SemanticModel model)
    {
        SyntaxNode? current = node;
        while (current != null)
        {
            // A namespace is a member of the compilation in the syntax tree, but it is a container and
            // not the declaration a reader points at: a position on `namespace` is in no declaration of
            // a member, and saying so is more useful than naming the namespace it opens.
            if (current is MemberDeclarationSyntax and not BaseNamespaceDeclarationSyntax
                || current is LocalFunctionStatementSyntax)
            {
                var symbol = model.GetDeclaredSymbol(current);
                if (symbol != null)
                {
                    return symbol;
                }
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// The declaration that contains another one. A method of a type is contained by the type, which is
    /// what a reader needs when it asked about a statement inside a body.
    /// </summary>
    private static ISymbol? Enclosing(ISymbol member, SemanticModel model)
    {
        var type = member.ContainingType;
        if (type == null)
        {
            return null;
        }

        var location = type.Locations.FirstOrDefault(candidate => candidate.IsInSource);
        if (location == null)
        {
            return null;
        }

        var node = location.SourceTree?.GetRoot().FindNode(location.SourceSpan);
        return node == null ? null : model.GetDeclaredSymbol(node);
    }

    /// <summary>
    /// The syntax nodes of the declaration of a symbol, mapped to the nodes the map records: the whole
    /// field declaration for a variable of a field or an event, and the declaration itself for a type,
    /// a member or an enum value. The nodes are ordered by file path and then by position, which is the
    /// order the map records the spans of a partial declaration in.
    /// </summary>
    public IReadOnlyList<SyntaxNode> DeclarationNodes(ISymbol symbol)
    {
        var nodes = new List<SyntaxNode>();
        foreach (var reference in symbol.OriginalDefinition.DeclaringSyntaxReferences)
        {
            var node = reference.GetSyntax();
            if (node is VariableDeclaratorSyntax declarator
                && declarator.Parent is VariableDeclarationSyntax declaration
                && declaration.Parent is FieldDeclarationSyntax field)
            {
                node = field;
            }
            else if (node is VariableDeclaratorSyntax eventDeclarator
                     && eventDeclarator.Parent is VariableDeclarationSyntax eventDeclaration
                     && eventDeclaration.Parent is EventFieldDeclarationSyntax eventField)
            {
                node = eventField;
            }

            nodes.Add(node);
        }

        nodes.Sort((left, right) =>
        {
            var byFile = string.CompareOrdinal(left.SyntaxTree.FilePath, right.SyntaxTree.FilePath);
            return byFile != 0 ? byFile : left.SpanStart.CompareTo(right.SpanStart);
        });

        return nodes;
    }

    /// <summary>One declaration as a card, in the shape of the map.</summary>
    public SymbolInfo ToCard(ISymbol symbol, LoadedProject project, CancellationToken cancellationToken = default)
    {
        if (symbol is IMethodSymbol { ReducedFrom: { } extension }) symbol = extension;
        var info = new SymbolInfo
        {
            Id = DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) ?? string.Empty,
            Name = symbol.Name,
            Namespace = _services.SymbolFormat.NamespaceOf(symbol),
            Kind = _services.SymbolFormat.KindOf(symbol),
            Signature = _services.SymbolFormat.Compact(symbol),
            Accessibility = _services.SymbolFormat.AccessibilityOf(symbol.DeclaredAccessibility),
            Project = project.Project,
            Documentation = Describe(symbol, project.Compilation, cancellationToken),
            IsObsolete = IsObsolete(symbol)
        };

        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        var spans = new List<string>();
        var nodes = DeclarationNodes(symbol);
        if (nodes.Count > 0)
        {
            // The map records the span of the declaration and not the span of the name written in it,
            // so a card that named the identifier would disagree with the map about the same code.
            foreach (var node in nodes)
            {
                var lineSpan = node.GetLocation().GetLineSpan();
                var file = _services.Paths.Relative(baseDirectory, lineSpan.Path);
                var span = ToSpan(lineSpan);
                spans.Add(span);
                info.Declarations.Add(new DeclarationLocation(file, span));
                if (info.File.Length == 0)
                {
                    info.File = file;
                    info.Span = span;
                }
            }
        }
        else
        {
            // A symbol with no syntax of its own, such as one of a package or a local that declares no
            // map entry, keeps the location the compiler reports for it.
            foreach (var location in symbol.Locations)
            {
                if (!location.IsInSource)
                {
                    continue;
                }

                var file = _services.Paths.Relative(baseDirectory, location.GetLineSpan().Path);
                var span = ToSpan(location.GetLineSpan());
                spans.Add(span);
                info.Declarations.Add(new DeclarationLocation(file, span));
                if (info.File.Length == 0)
                {
                    info.File = file;
                    info.Span = span;
                }
            }
        }

        info.Spans = spans.ToArray();
        return info;
    }

    /// <summary>
    /// The comment of a declaration as one description, read from the compilation the session holds and
    /// not from the map: the card answers a question about the code as it is now, and an
    /// <c>inheritdoc</c> of an override is resolved exactly as the map resolves it.
    /// </summary>
    private string Describe(ISymbol symbol, Compilation? compilation, CancellationToken cancellationToken) =>
        compilation == null
            ? string.Empty
            : _services.DocumentationReader.Read(symbol, compilation, cancellationToken).Render();

    /// <summary>
    /// The first sentence of the comment of a declaration, for an answer that is a list: one sentence
    /// keeps a declaration on one line, and the whole description is one <c>get_symbol</c> call away.
    /// </summary>
    private string DescribeInOneSentence(ISymbol symbol, Compilation? compilation, CancellationToken cancellationToken) =>
        compilation == null
            ? string.Empty
            : _services.XmlDocumentation.Sentence(Describe(symbol, compilation, cancellationToken));

    /// <summary>
    /// True when a declaration carries <c>[Obsolete]</c>: the same fact the map records as
    /// <c>isObsolete</c>. A caller that reads a card and then a line of the map must not be told two
    /// different things about one declaration.
    /// </summary>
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

    /// <summary>
    /// Stamps an answer with the generation of the session and whether the code moved on since it was
    /// compiled. Every answer goes through here, so none can claim to describe the current code without
    /// saying that it may not.
    /// </summary>
    private T Mark<T>(IReadOnlyList<LoadedProject> projects, T answer)
        where T : IAnswered
    {        answer.Generation = _session.Generation;
        foreach (var project in projects)
        {
            if (project.IsStale())
            {
                answer.Stale = true;
                break;
            }
        }

        if (answer.Stale && answer.Reason.Length == 0)
        {
            answer.Reason = "A source file changed after this compilation was built, so a signature or a span of "
                            + "this answer may no longer match the code in front of the reader. Call session_load to "
                            + "compile the code as it is now.";
        }

        return answer;
    }

    /// <summary>
    /// The sentence a refusal adds to its reason when the server was started without a fallback to the
    /// map. It names the flag, so a caller that wants the older answer knows how to ask for it again.
    /// </summary>
    private const string NoFallback =
        " This server was started with --no-map-fallback, so it refuses instead of describing the map of "
        + "the last build, whose code may have changed since.";

    /// <summary>
    /// An answer that describes nothing, for a question the loaded compilations cannot answer on a server
    /// that may not fall back to the map. A refusal is a distinct tier and not an empty result: a caller
    /// that saw no records with no reason would read them as a statement that the code holds none.
    /// </summary>
    private T Refuse<T>(T answer, string reason)
        where T : IAnswered
    {
        answer.Tier = SessionTiers.Refused;
        answer.Reason = reason + NoFallback;
        return Mark(Array.Empty<LoadedProject>(), answer);
    }

    /// <summary>
    /// An answer that names no record and says why, at the level the session could reach. It is not a
    /// refusal: nothing was described, and the reason says which call would describe it.
    /// </summary>
    private T NotFound<T>(T answer, string reason)
        where T : IAnswered
    {
        answer.Tier = SessionTiers.Map;
        answer.Reason = reason;
        return Mark(_session.LoadedProjects, answer);
    }

    /// <summary>
    /// The declaration of an id in the compilations the session holds. The project that declares the
    /// declaration in its own sources wins over a project that only references it: a symbol of a
    /// referencing compilation belongs to that compilation, and comparing it with the types of the
    /// declaring compilation silently matches nothing.
    /// </summary>
    private ISymbol? Resolve(string id, IReadOnlyList<LoadedProject> projects)
    {
        ISymbol? fallback = null;
        foreach (var project in projects)
        {
            if (project.Compilation == null)
            {
                continue;
            }

            var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(id, project.Compilation);
            if (symbol == null)
            {
                continue;
            }

            var original = symbol.OriginalDefinition;
            if (string.Equals(original.ContainingAssembly?.Name, project.AssemblyName, StringComparison.OrdinalIgnoreCase)
                && original.Locations.Any(location => location.IsInSource
                                                       && project.Compilation.ContainsSyntaxTree(location.SourceTree!)))
            {
                return original;
            }

            fallback ??= original;
        }

        return fallback;
    }

    /// <summary>
    /// Every written form of the name of a declaration. The offsets come from the syntax the session
    /// compiled, so a rename built from them replaces the name and nothing that merely looks like it.
    /// One name is reported once even when several projects compile the same file.
    /// </summary>
    public IReadOnlyList<NameOccurrence> Names(string id, CancellationToken cancellationToken = default)
    {
        var found = new List<NameOccurrence>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var project in _session.LoadedProjects)
        {
            if (project.Compilation == null)
            {
                continue;
            }

            var local = DocumentationCommentId.GetFirstSymbolForDeclarationId(id, project.Compilation);
            if (local == null)
            {
                continue;
            }

            var target = local.OriginalDefinition;
            var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;

            // The name written in a declaration is not a use of it: the semantic model binds it to the
            // declaration itself and reports no symbol for the node, so the declarations are read from
            // the locations of the symbol. Without them a rename would leave the declaration behind.
            foreach (var location in target.Locations)
            {
                if (!location.IsInSource)
                {
                    continue;
                }

                var file = _services.Paths.Relative(baseDirectory, location.GetLineSpan().Path);
                var key = file + "|" + location.SourceSpan.Start.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (seen.Add(key))
                {
                    found.Add(new NameOccurrence
                    {
                        File = file,
                        Start = location.SourceSpan.Start,
                        Length = location.SourceSpan.Length
                    });
                }
            }

            foreach (var tree in project.Compilation.SyntaxTrees)
            {
                var model = _models.Get(project.Compilation, tree);
                var file = _services.Paths.Relative(baseDirectory, tree.FilePath);

                foreach (var node in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
                {
                    if (node.Span.Length == 0)
                    {
                        continue;
                    }

                    var candidate = model.GetSymbolInfo(node).Symbol;
                    if (candidate == null || !IsSame(candidate, target))
                    {
                        continue;
                    }

                    var key = file + "|" + node.Span.Start.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    found.Add(new NameOccurrence
                    {
                        File = file,
                        Start = node.Span.Start,
                        Length = node.Span.Length
                    });
                }
            }
        }

        found.Sort((left, right) =>
        {
            var byFile = string.CompareOrdinal(left.File, right.File);
            return byFile != 0 ? byFile : left.Start.CompareTo(right.Start);
        });

        return found;
    }

    /// <summary>
    /// The uses of a declaration inside one project. The declaration is resolved in the compilation of
    /// that project and not taken from another one: a project that references a project by a compilation
    /// reference and a project that references it by an assembly bind two different symbols for one
    /// declaration, and comparing them across compilations would silently match nothing.
    /// </summary>
    private List<ReferenceLocation> CollectIn(LoadedProject project, string id)
    {
        var uses = new List<ReferenceLocation>();
        if (project.Compilation == null)
        {
            return uses;
        }

        var local = DocumentationCommentId.GetFirstSymbolForDeclarationId(id, project.Compilation);
        if (local == null)
        {
            return uses;
        }

        Collect(project, local.OriginalDefinition, uses);
        return uses;
    }

    /// <summary>
    /// The places a declaration is used in one project. The target is the declaration resolved in the
    /// compilation of this very project, so the symbols compared belong to one compilation.
    /// </summary>
    private void Collect(LoadedProject project, ISymbol target, List<ReferenceLocation> found)
    {
        var compilation = project.Compilation!;
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;

        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot();
            var file = _services.Paths.Relative(baseDirectory, tree.FilePath);

            foreach (var node in root.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (node.Span.Length == 0)
                {
                    continue;
                }

                var candidate = model.GetSymbolInfo(node).Symbol;
                if (candidate == null || !IsSame(candidate, target))
                {
                    continue;
                }

                // A declaration is not a use of itself: the name written in a declaration binds to that
                // declaration, and counting it would make every symbol its own reference. The location
                // of a symbol is the span of its name, so a node at exactly that span is the name in a
                // declaration and not a use of one.
                if (IsDeclarationName(candidate, node))
                {
                    continue;
                }

                found.Add(Location(model, node, file));
            }
        }
    }

    /// <summary>True when the node is the name written in a declaration of the symbol itself.</summary>
    private static bool IsDeclarationName(ISymbol symbol, SimpleNameSyntax node)
    {
        foreach (var location in symbol.Locations)
        {
            if (location.IsInSource && location.SourceSpan == node.Span)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSame(ISymbol candidate, ISymbol target)
    {
        var left = ((candidate as IMethodSymbol)?.ReducedFrom ?? candidate).OriginalDefinition;
        var right = target.OriginalDefinition;
        if (SymbolEqualityComparer.Default.Equals(left, right))
        {
            return true;
        }

        // A constructed name binds the type of a constructor, while the id of a declaration names the
        // constructor itself; both are a use of the declaration a reader asked about.
        var constructed = candidate as IMethodSymbol;
        if (constructed?.MethodKind == MethodKind.Constructor)
        {
            return SymbolEqualityComparer.Default.Equals(constructed.ContainingType?.OriginalDefinition, right);
        }

        return false;
    }

    private ReferenceLocation Location(SemanticModel model, SimpleNameSyntax node, string file)
    {
        var position = node.GetLocation().GetLineSpan();
        var line = position.StartLinePosition.Line;
        var text = model.SyntaxTree.GetText().Lines[line].ToString().Trim();

        return new ReferenceLocation
        {
            Id = EnclosingId(model, node),
            File = file,
            At = (line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                 + ":" + (position.StartLinePosition.Character + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
            Text = text
        };
    }

    /// <summary>The declaration a use sits in, so a reader knows which member to open.</summary>
    private static string EnclosingId(SemanticModel model, SyntaxNode node)
    {
        var current = node.Parent;
        while (current != null)
        {
            if (current is MemberDeclarationSyntax)
            {
                var symbol = model.GetDeclaredSymbol(current);
                if (symbol != null)
                {
                    return DocumentationCommentId.CreateDeclarationId(symbol) ?? string.Empty;
                }
            }

            current = current.Parent;
        }

        return string.Empty;
    }

    /// <summary>
    /// The uses of a declaration as the map of the last build recorded them. The map holds the reverse
    /// edges of the declarations it describes, so an answer at this level is the same set of ids the
    /// build worked out, without a compilation.
    /// </summary>
    private ReferenceResult ReferencesFromMap(string id, int limit, string? cursor)
    {
        var result = new ReferenceResult
        {
            Root = _session.Root,
            Id = id,
            Tier = SessionTiers.Map,
            Reason = _map.Symbols.Count == 0
                ? _map.Reason
                : "Answered from the map of the last build: the files and spans of the uses are not part of a map, "
                  + "so each entry names the declaration that uses this one. Call session_load for the places."
        };

        foreach (var symbol in _map.Symbols)
        {
            if (!string.Equals(symbol.Id, id, StringComparison.Ordinal))
            {
                continue;
            }

            result.Signature = symbol.Signature;
            var users = new List<ReferenceLocation>();
            foreach (var user in symbol.UsedBy)
            {
                users.Add(new ReferenceLocation { Id = user });
            }

            // The reverse edges of the map are a set of declarations, not of places: one declaration
            // counted once, however many times it uses the target.
            result.Count = users.Count;
            return Page(
                result,
                users.Select(location => (location.Id, Info: (object)location)).ToList(),
                limit,
                cursor,
                (answer, page) => answer.References = page.Cast<ReferenceLocation>().ToArray());
        }

        result.Reason = _map.Symbols.Count == 0
            ? _map.Reason
            : "The declaration " + id + " is in no map this session read, so its uses are unknown.";
        return result;
    }

    private IndexResult? IndexOf(LoadedProject project, CancellationToken cancellationToken)
    {
        if (project.Compilation == null || project.Request == null)
        {
            return null;
        }

        // The key names the compilation and not only the project: a reload replaces the compilation of
        // a project, and an index built from the text as it was would answer for code that is no longer
        // there. A generation changes on every load, so it is the part that makes the key differ.
        var prefix = project.ProjectPath + "|";
        var key = prefix + project.Generation.ToString(System.Globalization.CultureInfo.InvariantCulture);
        lock (_gate)
        {
            IndexResult cached;
            if (_indexes.TryGetValue(key, out cached!))
            {
                return cached;
            }
        }

        var index = _services.ProjectIndexer.Index(project.Compilation, project.Request, cancellationToken);

        lock (_gate)
        {
            // A session lives as long as its client and a reload changes the generation on every load,
            // so an entry of the previous generation is unreachable the moment this one is stored. It
            // is dropped here: otherwise the cache keeps one index per generation forever, and the
            // dictionary grows with every reload of the session to the cap of the whole server.
            List<string>? stale = null;
            foreach (var existing in _indexes.Keys)
            {
                if (!string.Equals(existing, key, StringComparison.OrdinalIgnoreCase)
                    && existing.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    (stale ??= new List<string>()).Add(existing);
                }
            }

            if (stale != null)
            {
                foreach (var existing in stale)
                {
                    _indexes.Remove(existing);
                }
            }

            _indexes[key] = index;
        }

        return index;
    }

    /// <summary>
    /// The family of a type. The chain of base types is walked from the declaration itself, so a reader
    /// gets what it would write as <c>Derived : Middle : Base</c>; derived types are searched in the
    /// compilations this session holds, because a type outside them is not something a session can see.
    /// </summary>
    public HierarchyResult Hierarchy(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var result = new HierarchyResult
        {
            Root = _session.Root,
            Id = id,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return _session.MapFallback
                ? NotFound(result, "No project of this session is loaded, so the family of " + id
                                   + " is unknown. Call session_load first.")
                : Refuse(result, "No project of this session is loaded, so the family of " + id
                                 + " is unknown. Call session_load first.");
        }

        var target = Resolve(id, projects) as INamedTypeSymbol;
        if (target == null)
        {
            return _session.MapFallback
                ? NotFound(result, "The declaration " + id + " is not a type this session holds, so its family is unknown.")
                : Refuse(result, "The declaration " + id + " is not a type this session holds, so its family is unknown.");
        }

        result.Signature = _services.SymbolFormat.Compact(target);
        result.Kind = _services.SymbolFormat.KindOf(target);
        result.Documentation = DescribeInOneSentence(target, DeclaringCompilation(target, projects), cancellationToken);

        var bases = new List<HierarchyEntry>();
        var current = target.BaseType;
        while (current != null && current.SpecialType != SpecialType.System_Object)
        {
            bases.Add(EntryOf(current, projects, cancellationToken));
            current = current.BaseType;
        }

        result.BaseTypes = bases.ToArray();

        var interfaces = new List<HierarchyEntry>();
        foreach (var @interface in target.AllInterfaces)
        {
            interfaces.Add(EntryOf(@interface, projects, cancellationToken));
        }

        interfaces.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        result.Interfaces = interfaces.ToArray();

        var derived = new List<HierarchyEntry>();
        foreach (var project in projects)
        {
            foreach (var tree in project.Compilation!.SyntaxTrees)
            {
                var model = project.Compilation.GetSemanticModel(tree);
                foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                {
                    var symbol = model.GetDeclaredSymbol(declaration) as INamedTypeSymbol;
                    if (symbol == null || SymbolEqualityComparer.Default.Equals(symbol, target))
                    {
                        continue;
                    }

                    if (Extends(symbol, target))
                    {
                        derived.Add(EntryOf(symbol, project.Compilation, cancellationToken));
                    }
                }
            }
        }

        // A project that references another holds both descriptions of one type; a caller wants it once.
        derived.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        var unique = new List<HierarchyEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in derived)
        {
            if (seen.Add(entry.Id))
            {
                unique.Add(entry);
            }
        }

        return Mark(projects, Page(
            result,
            unique.Select(entry => (entry.Id, Info: (object)entry)).ToList(),
            limit,
            cursor,
            (answer, page) => answer.DerivedTypes = page.Cast<HierarchyEntry>().ToArray()));
    }

    /// <summary>
    /// The problems the compiler reports about the code this session holds. Only the compiler: a
    /// session compiles and never runs an analyzer, so the answer says that in its reason rather than
    /// letting an empty list read as a clean project.
    /// </summary>
    public DiagnosticsResult Diagnostics(
        string? project,
        int limit,
        string? cursor = null,
        string? severity = null,
        string? id = null,
        string? file = null,
        CancellationToken cancellationToken = default, bool includeGenerated = true)
    {
        var result = new DiagnosticsResult
        {
            Root = _session.Root,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            result.Code = "compilation_not_loaded";
            result.NextAction = "session_load";
            return _session.MapFallback
                ? NotFound(result, "No project of this session is loaded, so no diagnostic is known. A map holds "
                                   + "declarations and not their errors: call session_load first.")
                : Refuse(result, "No project of this session is loaded, so no diagnostic is known. A map holds "
                                 + "declarations and not their errors: call session_load first.");
        }

        if (projects.Select(item => item.ChangeCode()).FirstOrDefault(code => code.Length > 0) is { } change)
        {
            result.Code = change;
            result.NextAction = "session_load";
            result.Stale = true;
            result.Generation = _session.Generation;
            return Refuse(result, "Project inputs changed. Call session_load before requesting diagnostics.");
        }

        var selected = new List<LoadedProject>();
        foreach (var loaded in projects)
        {
            if (string.IsNullOrWhiteSpace(project)
                || string.Equals(loaded.Project, project.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(loaded.AssemblyName, project.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                selected.Add(loaded);
            }
        }

        if (selected.Count == 0)
        {
            var reason = "No loaded project matches '" + project + "'.";
            return _session.MapFallback
                ? NotFound(result, reason)
                : Refuse(result, reason);
        }

        var found = new List<DiagnosticItem>();
        var names = new List<string>();
        foreach (var loaded in selected)
        {
            names.Add(loaded.Project);
            foreach (var diagnostic in loaded.Compilation!.GetDiagnostics(cancellationToken))
            {
                if (diagnostic.Severity == DiagnosticSeverity.Hidden)
                {
                    continue;
                }

                var item = ToItem(loaded, diagnostic);
                if (!includeGenerated && (("/" + item.File).Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || item.File.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                    || item.File.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase))) continue;
                if (!Selected(item, severity, id, file))
                {
                    continue;
                }

                found.Add(item);
            }
        }

        // An error comes before a warning, and a file before a position in it: a reader fixes what
        // stops the build before it looks at what merely annoys it.
        found.Sort((left, right) =>
        {
            var bySeverity = SeverityRank(left.Severity).CompareTo(SeverityRank(right.Severity));
            if (bySeverity != 0)
            {
                return bySeverity;
            }

            var byFile = string.CompareOrdinal(left.File, right.File);
            return byFile != 0 ? byFile : string.CompareOrdinal(left.Span, right.Span);
        });

        result.CountsById = found.GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.Count());
        result.Projects = names.ToArray();
        result.Count = found.Count;
        result.Errors = found.Count(item => item.Severity == "error");
        result.Reason = "The compiler of this session: analyzers and source generators of the project were not run, "
                        + "so a rule or a generated member they would add is not part of this answer. An error about a "
                        + "name that a generator declares, such as the API of a compile-time container, is therefore "
                        + "reported here even though the build compiles it.";

        return Mark(selected, Page(
            result,
            found.Select(item => (Key(item), Info: (object)item)).ToList(),
            limit,
            cursor,
            (answer, page) => answer.Diagnostics = page.Cast<DiagnosticItem>().ToArray()));
    }

    /// <summary>
    /// True when a problem of the answer passes the filters a caller gave. A filter that names nothing is
    /// not a filter, and a rule id is matched exactly: <c>CS</c> would select every compiler problem and
    /// is not what a caller writing <c>CS0103</c> means.
    /// </summary>
    private static bool Selected(DiagnosticItem item, string? severity, string? id, string? file)
    {
        if (!string.IsNullOrWhiteSpace(severity)
            && !string.Equals(item.Severity, severity.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(id)
            && !string.Equals(item.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(file)
               || item.File.EndsWith(file.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What a change to one declaration reaches. The edge between two projects is the project
    /// reference the build reported, so the answer follows the same graph the compiler follows; the
    /// uses inside each project are the places a caller would have to read before changing it.
    /// </summary>
    public ImpactResult Impact(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var result = new ImpactResult
        {
            Root = _session.Root,
            Id = id,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return _session.MapFallback
                ? NotFound(result, "No project of this session is loaded, so the impact of " + id
                                   + " is unknown. Call session_load first.")
                : Refuse(result, "No project of this session is loaded, so the impact of " + id
                                 + " is unknown. Call session_load first.");
        }

        var target = Resolve(id, projects);
        if (target == null)
        {
            return _session.MapFallback
                ? NotFound(result, "The declaration " + id + " belongs to no project this session loaded, so a change "
                                   + "to it reaches nothing this session can see.")
                : Refuse(result, "The declaration " + id + " belongs to no project this session loaded, so a change "
                                 + "to it reaches nothing this session can see.");
        }

        result.Signature = _services.SymbolFormat.Compact(target);

        var declaringAssembly = target.ContainingAssembly?.Name ?? string.Empty;
        foreach (var project in projects)
        {
            if (string.Equals(project.AssemblyName, declaringAssembly, StringComparison.OrdinalIgnoreCase))
            {
                result.DeclaringProject = project.Project;
                break;
            }
        }

        var related = new HashSet<string>(StringComparer.Ordinal) { id };
        var declarations = new Dictionary<string, List<string>>();
        if (id.StartsWith("M:", StringComparison.Ordinal) || id.StartsWith("P:", StringComparison.Ordinal)
            || id.StartsWith("E:", StringComparison.Ordinal))
        {
            var semantic = new RoslynQuery(_services, _session, this, _budget, _models);
            var queue = new Queue<string>();
            queue.Enqueue(id);
            while (queue.TryDequeue(out var current))
            {
                foreach (var entry in semantic.Overrides(current, cancellationToken).Entries)
                {
                    if (entry.Relation is not ("implements" or "implementsImplicitly" or "overrides")
                        || !related.Add(entry.Id)) continue;
                    queue.Enqueue(entry.Id);
                    foreach (var owner in projects)
                    {
                        if (owner.Compilation == null) continue;
                        var declared = DocumentationCommentId.GetFirstSymbolForDeclarationId(entry.Id, owner.Compilation);
                        if (!SymbolEqualityComparer.Default.Equals(declared?.ContainingAssembly, owner.Compilation.Assembly)) continue;
                        if (!declarations.TryGetValue(owner.Project, out var locations))
                            declarations[owner.Project] = locations = new List<string>();
                        locations.Add(entry.File);
                    }
                }
            }
        }

        var searched = new List<string>();
        var entries = new List<ImpactEntry>();
        foreach (var project in projects)
        {
            searched.Add(project.Project);
            if (project.Compilation == null
                || string.Equals(project.AssemblyName, declaringAssembly, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var uses = related.SelectMany(symbol => CollectIn(project, symbol)).DistinctBy(Key).ToList();
            if (declarations.TryGetValue(project.Project, out var locations))
                uses.AddRange(locations.Select(path => new ReferenceLocation { File = path }));
            if (uses.Count == 0)
            {
                continue;
            }

            var files = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var use in uses)
            {
                if (seen.Add(use.File))
                {
                    files.Add(use.File);
                }
            }

            files.Sort(StringComparer.Ordinal);
            entries.Add(new ImpactEntry
            {
                Project = project.Project,
                AssemblyName = project.AssemblyName,
                Via = ChainTo(projects, declaringAssembly, project.AssemblyName),
                IsTest = IsTestProject(project),
                TestMembers = IsTestProject(project)
                    ? uses.Select(item => item.Id).Where(name => name.Length > 0).Distinct().Order(StringComparer.Ordinal).ToArray()
                    : [],
                Uses = uses.Count,
                Files = files.ToArray()
            });
        }

        // A project one step away is the one a change breaks first, so it comes first; within one step
        // the order is the ordinal order of the name, which is the order a reader can predict.
        entries.Sort((left, right) =>
        {
            var byDistance = left.Via.Length.CompareTo(right.Via.Length);
            return byDistance != 0 ? byDistance : string.CompareOrdinal(left.Project, right.Project);
        });

        result.Searched = searched.ToArray();
        result.Count = entries.Count;
        result.Tests = entries.Count(entry => entry.IsTest);
        result.Reason = "Only the projects this session loaded, including overrides and implementations: a project that binds the "
                        + "declaration through reflection, and a project whose compilation is not loaded, are not part of "
                        + "this answer.";

        return Mark(projects, Page(
            result,
            entries.Select(entry => (entry.Project, Info: (object)entry)).ToList(),
            limit,
            cursor,
            (answer, page) => answer.Projects = page.Cast<ImpactEntry>().ToArray()));
    }

    /// <summary>
    /// The chain of projects from the one that declares a symbol to the one that uses it, or a chain of
    /// one link when the reference graph does not connect them. A chain of one is honest: the project
    /// uses the declaration, and the reason the graph does not explain it is a reference this session
    /// could not see.
    /// </summary>
    private static string[] ChainTo(
        IReadOnlyList<LoadedProject> projects,
        string declaringAssembly,
        string target)
    {
        var start = new List<string> { declaringAssembly };
        if (string.Equals(declaringAssembly, target, StringComparison.OrdinalIgnoreCase))
        {
            return start.ToArray();
        }

        var queue = new Queue<List<string>>();
        queue.Enqueue(start);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { declaringAssembly };

        while (queue.Count > 0)
        {
            var chain = queue.Dequeue();
            var current = chain[chain.Count - 1];
            foreach (var project in projects)
            {
                if (project.Request == null || visited.Contains(project.AssemblyName))
                {
                    continue;
                }

                var references = false;
                foreach (var assembly in project.Request.ProjectReferenceAssemblies)
                {
                    if (string.Equals(assembly, current, StringComparison.OrdinalIgnoreCase))
                    {
                        references = true;
                        break;
                    }
                }

                if (!references)
                {
                    continue;
                }

                visited.Add(project.AssemblyName);
                var next = new List<string>(chain) { project.AssemblyName };
                if (string.Equals(project.AssemblyName, target, StringComparison.OrdinalIgnoreCase))
                {
                    return next.ToArray();
                }

                queue.Enqueue(next);
            }
        }

        return new[] { target };
    }

    /// <summary>
    /// True when a project references a test framework. It is read from the references of the project
    /// and not from its name: a test project that is named otherwise is still a test project, and a
    /// library whose name contains <c>Tests</c> is not one.
    /// </summary>
    private static bool IsTestProject(LoadedProject project)
    {
        if (project.Request == null)
        {
            return false;
        }

        string[] markers =
        [
            "xunit",
            "nunit",
            "mstest",
            "microsoft.visualstudio.testplatform",
            "microsoft.testplatform"
        ];

        foreach (var path in project.Request.ReferencePaths)
        {
            var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            foreach (var marker in markers)
            {
                if (name.StartsWith(marker, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>The rank of a severity: an error before a warning before an info.</summary>
    private static int SeverityRank(string severity) => severity switch
    {
        "error" => 0,
        "warning" => 1,
        _ => 2
    };

    /// <summary>The key a cursor of a diagnostic names: its file, place and rule.</summary>
    private static string Key(DiagnosticItem item) => item.File + "|" + item.Span + "|" + item.Id + "|" + item.Message;

    /// <summary>One problem of one project, as a reader of the answer sees it.</summary>
    public DiagnosticItem ToItem(LoadedProject project, Diagnostic diagnostic)
    {
        var item = new DiagnosticItem
        {
            Id = diagnostic.Id,
            Severity = diagnostic.Severity.ToString().ToLowerInvariant(),
            Message = diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            Project = project.Project
        };

        if (!diagnostic.Location.IsInSource)
        {
            return item;
        }

        var span = diagnostic.Location.GetLineSpan();
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        item.File = _services.Paths.Relative(baseDirectory, span.Path);
        item.Span = ToSpan(span);

        var tree = diagnostic.Location.SourceTree;
        if (tree != null && span.StartLinePosition.Line < tree.GetText().Lines.Count)
        {
            item.Text = tree.GetText().Lines[span.StartLinePosition.Line].ToString().Trim();
        }

        return item;
    }

    /// <summary>A span in the one shape the map and every answer of a session use.</summary>
    private static string ToSpan(FileLinePositionSpan span) =>
        (span.StartLinePosition.Line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ":" + (span.StartLinePosition.Character + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        + "-" + (span.EndLinePosition.Line + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ":" + (span.EndLinePosition.Character + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>True when a type extends or implements the target, directly or through its family.</summary>
    private static bool Extends(INamedTypeSymbol candidate, INamedTypeSymbol target)
    {
        var current = candidate.BaseType;
        while (current != null)
        {
            if (IsSameDeclaration(current, target))
            {
                return true;
            }

            current = current.BaseType;
        }

        foreach (var @interface in candidate.AllInterfaces)
        {
            if (IsSameDeclaration(@interface, target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when two declarations describe one declaration. A symbol of a referencing compilation is
    /// not equal to the same declaration resolved in its own compilation, so the documentation id is
    /// the identity that survives two compilations of one solution.
    /// </summary>
    private static bool IsSameDeclaration(ISymbol left, ISymbol right)
    {
        if (SymbolEqualityComparer.Default.Equals(left.OriginalDefinition, right.OriginalDefinition))
        {
            return true;
        }

        var leftId = DocumentationCommentId.CreateDeclarationId(left.OriginalDefinition);
        var rightId = DocumentationCommentId.CreateDeclarationId(right.OriginalDefinition);
        return !string.IsNullOrEmpty(leftId) && string.Equals(leftId, rightId, StringComparison.Ordinal);
    }

    /// <summary>
    /// The compilation of the project that declares a type, or <c>null</c> for a type of another
    /// assembly. A comment of a framework or package type is not part of a compilation this session
    /// holds, so a reader is told that the type is not described here rather than that it has no
    /// comment.
    /// </summary>
    private static Compilation? DeclaringCompilation(ISymbol symbol, IReadOnlyList<LoadedProject> projects)
    {
        var assembly = symbol.OriginalDefinition.ContainingAssembly?.Name;
        if (string.IsNullOrEmpty(assembly))
        {
            return null;
        }

        foreach (var project in projects)
        {
            if (project.Compilation != null && string.Equals(project.AssemblyName, assembly, StringComparison.Ordinal))
            {
                return project.Compilation;
            }
        }

        return null;
    }

    /// <summary>One type as an answer to a client describes it.</summary>
    private HierarchyEntry EntryOf(
        INamedTypeSymbol symbol,
        IReadOnlyList<LoadedProject> projects,
        CancellationToken cancellationToken) =>
        EntryOf(symbol, DeclaringCompilation(symbol, projects), cancellationToken);

    /// <summary>One type as an answer to a client describes it.</summary>
    private HierarchyEntry EntryOf(INamedTypeSymbol symbol, Compilation? compilation, CancellationToken cancellationToken)
    {
        var entry = new HierarchyEntry
        {
            Id = DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) ?? string.Empty,
            Name = symbol.Name,
            Kind = _services.SymbolFormat.KindOf(symbol),
            Signature = _services.SymbolFormat.Compact(symbol),
            Project = symbol.ContainingAssembly?.Name ?? string.Empty,
            Documentation = DescribeInOneSentence(symbol, compilation, cancellationToken)
        };

        var nodes = DeclarationNodes(symbol);
        if (nodes.Count == 0)
        {
            return entry;
        }

        var span = nodes[0].GetLocation().GetLineSpan();
        entry.File = _services.Paths.Relative(_session.Root, span.Path);
        entry.Span = ToSpan(span);
        return entry;
    }
    private SymbolInfo ToInfo(SymbolEntry entry) => new()
    {
        Id = entry.Id,
        Name = entry.Name,
        Namespace = entry.Namespace,
        Kind = entry.Kind,
        Signature = entry.Signature,
        Accessibility = entry.Accessibility,
        File = entry.File,
        Span = entry.Span,
        Project = entry.Project,
        Documentation = entry.Documentation,
        IsObsolete = entry.IsObsolete,
        Spans = entry.Spans
    };

    /// <summary>
    /// The answer of the level below a compilation: the declarations a build wrote down. It costs a
    /// file read, and it says what the caller would gain by loading a project.
    /// </summary>
    private SymbolSearchResult FindInMap(string query, int limit, string? cursor, bool inDocumentation)
    {
        var result = new SymbolSearchResult
        {
            Root = _session.Root,
            Tier = SessionTiers.Map,
            Reason = _map.Symbols.Count == 0
                ? _map.Reason + " A project can also be compiled: call session_load for the code as it is now."
                : "Answered from the map of the last build; call session_load to describe the code as it is now."
        };

        var found = new List<SymbolEntry>();
        foreach (var symbol in _map.Symbols)
        {
            if (Matches(symbol, query, inDocumentation))
            {
                found.Add(symbol);
            }
        }

        found.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        result.Searched = _map.Sources.ToArray();
        return Mark(
            Array.Empty<LoadedProject>(),
            Page(
                result,
                found.Select(entry => (entry.Id, Info: (object)ToInfo(entry))).ToList(),
                limit,
                cursor,
                (answer, page) => answer.Symbols = page.Cast<SymbolInfo>().ToArray()));
    }

    /// <summary>
    /// True when a declaration answers a search. A query is matched against the name, and against the
    /// qualified id as well, so a caller may paste the id of a declaration it saw in the map. The comment
    /// of a declaration is searched only when the caller asked for it: a name match is what a search is
    /// for by default, and a word of a description would push the declarations named that word out of the
    /// page.
    /// </summary>
    private static bool Matches(SymbolEntry entry, string query, bool inDocumentation)
    {
        return entry.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
               || entry.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
               || entry.Signature.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
               || (inDocumentation && entry.Documentation.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
