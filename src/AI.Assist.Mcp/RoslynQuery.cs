using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Text.Encodings.Web;
using System.Text.Json;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace AI.Assist.Mcp;

/// <summary>
/// The questions only a bound compilation can answer: what the compiler resolved a position to, and
/// what it says about text that is not on disk yet.
/// </summary>
/// <remarks>
/// These answers do not pass through the map. The map of a build holds declarations and the edges
/// between them, and a question about one use — which overload, which alias, which constant — is
/// about a binding that exists only in a compilation. The service therefore reads the syntax and the
/// semantic model of the projects the session holds, and it answers nothing when the session holds
/// none: an answer invented from the text would be a guess dressed as a compiler result.
/// </remarks>
public interface IRoslynQuery
{
    /// <summary>
    /// What the compiler binds at a 1-based position of a file: the symbol, the candidates it refused,
    /// the alias of a name and the constant of an expression.
    /// </summary>
    ResolveResult Resolve(string file, int line, int column, CancellationToken cancellationToken = default);

    /// <summary>
    /// The problems of one file, over <paramref name="text"/> when a caller supplies it and over the
    /// file on disk otherwise. It writes nothing: the text is parsed and substituted into the
    /// compilation the session holds.
    /// </summary>
    CheckResult Check(string file, string? text, CancellationToken cancellationToken = default);

    /// <summary>
    /// The type of the expression at a 1-based position and the conversion its context applies: what
    /// <c>var</c> stands for, what a lambda became, which implicit conversion an argument went through.
    /// </summary>
    TypeResult Type(string file, int line, int column, CancellationToken cancellationToken = default);

    /// <summary>
    /// The members a type declares, across every file of a partial type, in the shape of the map.
    /// </summary>
    MembersResult Members(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the statements of a range read, write and capture, and how the range leaves the flow of the
    /// method that holds it.
    /// </summary>
    DataFlowResult DataFlow(string file, int startLine, int endLine, CancellationToken cancellationToken = default);

    /// <summary>
    /// The using directives of a file, the names it uses without importing the namespace that declares
    /// them, and the namespaces that would make each of them bind.
    /// </summary>
    UsingsResult Usings(string file, CancellationToken cancellationToken = default);

    /// <summary>
    /// The calls the body of one member makes, followed to <paramref name="depth"/> edges.
    /// </summary>
    CallGraphResult CallGraph(string id, int depth, CancellationToken cancellationToken = default, string direction = "outgoing");

    /// <summary>
    /// What implements and what overrides one declaration, from the symbol table of the compilation.
    /// </summary>
    OverridesResult Overrides(string id, CancellationToken cancellationToken = default);
}

/// <summary>The semantic questions of one session, asked of the compilations it holds.</summary>
public sealed class RoslynQuery : IRoslynQuery
{
    private readonly IServices _services;
    private readonly IWorkspaceSession _session;
    private readonly ISymbolQuery _symbols;
    private readonly IResponseBudget _budget;
    private readonly ISemanticModels _models;

    /// <summary>The shape an answer is measured in: the same one the tool serializes it with.</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public RoslynQuery(
        IServices services,
        IWorkspaceSession session,
        ISymbolQuery symbols,
        IResponseBudget? budget = null,
        ISemanticModels? models = null)
    {
        _services = services;
        _session = session;
        _symbols = symbols;
        _budget = budget ?? new ResponseBudget(ResponseBudget.Default);
        _models = models ?? new SemanticModels();
    }

    public ResolveResult Resolve(string file, int line, int column, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new ResolveResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so no position can be resolved: a binding exists only in "
                + "a compilation. Call session_load first.",
                projects);
        }

        if (line <= 0 || column <= 0)
        {
            throw new ArgumentException("A line and a column of a position are 1-based and positive.");
        }

        if (!Locate(result.File, line, column, projects, out var project, out var model, out var node))
        {
            return Explain(
                result,
                "No loaded project compiles a file named '" + result.File + "', or the position lies past its "
                + "last line. The answer names no binding rather than guessing one from a similar place.",
                projects);
        }

        var text = model.SyntaxTree.GetText();
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        result.File = _services.Paths.Relative(baseDirectory, model.SyntaxTree.FilePath);
        result.At = line.ToString(CultureInfo.InvariantCulture) + ":" + column.ToString(CultureInfo.InvariantCulture);
        result.Text = text.Lines[line - 1].ToString().Trim();
        result.Node = node.Kind().ToString();

        var info = model.GetSymbolInfo(node);
        if (info.Symbol != null)
        {
            result.Symbol = _symbols.ToCard(info.Symbol, project);
        }
        else if (info.CandidateSymbols.Length > 0)
        {
            var candidates = new List<SymbolInfo>();
            foreach (var candidate in info.CandidateSymbols)
            {
                candidates.Add(_symbols.ToCard(candidate, project));
            }

            result.Candidates = candidates.ToArray();
            result.CandidateReason = Reason(info.CandidateReason);
            result.Reason = "The compiler bound no single symbol here: it considered " 
                            + candidates.Count.ToString(CultureInfo.InvariantCulture) + " candidate(s) and chose "
                            + "none. The candidates are the set a caller has to disambiguate.";
        }

        if (node is IdentifierNameSyntax)
        {
            var alias = model.GetAliasInfo(node);
            if (alias != null)
            {
                result.Alias = alias.Target.ToDisplayString();
            }
        }

        var constant = model.GetConstantValue(node);
        if (constant.HasValue)
        {
            result.HasConstant = true;
            result.Constant = Render(constant.Value);
        }

        return Mark(projects, result);
    }

    public CheckResult Check(string file, string? text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new CheckResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation,
            Checked = text == null ? "file" : "text"
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so no file can be checked: a diagnostic exists only in a "
                + "compilation. Call session_load first.",
                projects);
        }

        foreach (var project in projects)
        {
            var compilation = project.Compilation!;
            var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (!IsFile(baseDirectory, tree, result.File))
                {
                    continue;
                }

                result.File = _services.Paths.Relative(baseDirectory, tree.FilePath);

                // The text of a caller is parsed with the options of the tree it replaces, so a check of an
                // edit sees the same language version and the same preprocessor symbols as the build does.
                var checkedTree = text == null
                    ? tree
                    : CSharpSyntaxTree.ParseText(
                        SourceText.From(text),
                        (CSharpParseOptions?)tree.Options,
                        path: tree.FilePath);

                var checkedCompilation = text == null ? compilation : compilation.ReplaceSyntaxTree(tree, checkedTree);
                var model = checkedCompilation.GetSemanticModel(checkedTree);
                var found = new List<DiagnosticItem>();
                var errors = 0;
                foreach (var diagnostic in model.GetDiagnostics(cancellationToken: cancellationToken))
                {
                    if (diagnostic.Severity == DiagnosticSeverity.Hidden)
                    {
                        continue;
                    }

                    var item = _symbols.ToItem(project, diagnostic);
                    if (diagnostic.Severity == DiagnosticSeverity.Error)
                    {
                        errors++;
                    }

                    found.Add(item);
                }

                result.Errors = errors;
                result.Diagnostics = found.ToArray();
                if (text != null)
                {
                    var previous = compilation.GetSemanticModel(tree).GetDiagnostics(cancellationToken: cancellationToken)
                        .Where(d => d.Severity != DiagnosticSeverity.Hidden).Select(d => _symbols.ToItem(project, d)).ToList();
                    var introduced = new List<DiagnosticItem>();
                    foreach (var item in found)
                    {
                        var index = previous.FindIndex(old => old.Id == item.Id && old.Message == item.Message && old.Severity == item.Severity);
                        if (index < 0) introduced.Add(item);
                        else previous.RemoveAt(index);
                    }
                    result.Introduced = introduced.ToArray();
                    result.Resolved = previous.ToArray();
                }
                result.Reason = text == null
                    ? "The answer describes the file as it is on disk. Only the compiler runs: an analyzer or a "
                      + "source generator of the project adds no diagnostic here."
                    : "The answer describes the text the caller sent, substituted into the compilation this "
                      + "session holds; no file was written. Only the compiler runs, so an analyzer adds nothing.";
                return Mark(projects, result);
            }
        }

        return Explain(
            result,
            "No loaded project compiles a file named '" + result.File + "'. A check needs the compilation that "
            + "file belongs to: load its project, or name the path as the session spells it.",
            projects);
    }

    public TypeResult Type(string file, int line, int column, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new TypeResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so no type can be inferred: a type of an expression exists "
                + "only in a compilation. Call session_load first.",
                projects);
        }

        if (line <= 0 || column <= 0)
        {
            throw new ArgumentException("A line and a column of a position are 1-based and positive.");
        }

        if (!Locate(result.File, line, column, projects, out var project, out var model, out var node))
        {
            return Explain(
                result,
                "No loaded project compiles a file named '" + result.File + "', or the position lies past its "
                + "last line. The answer names no type rather than guessing one from a similar place.",
                projects);
        }

        var text = model.SyntaxTree.GetText();
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        result.File = _services.Paths.Relative(baseDirectory, model.SyntaxTree.FilePath);
        result.At = line.ToString(CultureInfo.InvariantCulture) + ":" + column.ToString(CultureInfo.InvariantCulture);
        result.Text = text.Lines[line - 1].ToString().Trim();

        // A caret on the name of a method asks about the call: the name alone is a method group, which has
        // no type of its own, while the call has the type a reader is after.
        var expression = node.FirstAncestorOrSelf<VariableDeclaratorSyntax>() is { } variable
            && variable.Identifier.Span.Contains(node.SpanStart) ? variable.Initializer?.Value : Value(node);
        if (expression == null)
        {
            result.Expression = node.ToString();
            result.Reason = "The position holds no expression with a type: a statement, a directive or a name in a "
                            + "declaration has none. Ask about an expression instead.";
            return Mark(projects, result);
        }

        result.Expression = expression.ToString();
        var info = model.GetTypeInfo(expression);
        var type = info.Type ?? info.ConvertedType;
        if (type == null)
        {
            result.Reason = "The position holds no expression with a type: a statement, a directive or a name in a "
                            + "declaration has none. Ask about an expression instead.";
            return Mark(projects, result);
        }

        result.Type = _services.SymbolFormat.Compact(type);
        result.TypeId = DocumentationCommentId.CreateDeclarationId(type.OriginalDefinition) ?? string.Empty;
        result.TypeKind = Describe(type);
        result.IsTuple = type.IsTupleType;
        result.ConvertedType = info.ConvertedType == null ? string.Empty : _services.SymbolFormat.Compact(info.ConvertedType);
        result.Conversion = model.GetConversion(expression).ToString();
        result.Converted = info.ConvertedType != null
                           && info.Type != null
                           && !SymbolEqualityComparer.Default.Equals(info.Type, info.ConvertedType);

        var declaration = _symbols.DeclarationNodes(type.OriginalDefinition).FirstOrDefault();
        if (declaration != null)
        {
            var location = declaration.GetLocation().GetLineSpan();
            result.DeclaredIn = _services.Paths.Relative(baseDirectory, location.Path);
            result.DeclaredAt = ToSpan(location);
        }

        return Mark(projects, result);
    }

    public MembersResult Members(string id, int limit, string? cursor = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new MembersResult
        {
            Root = _session.Root,
            Id = id,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so the members of " + result.Id + " are unknown. Call "
                + "session_load first.",
                projects);
        }

        var type = ResolveType(result.Id, projects);
        if (type == null)
        {
            return Explain(
                result,
                "The declaration " + result.Id + " is not a type this session holds, so its members are unknown.",
                projects);
        }

        var project = ProjectOf(type, projects);
        if (project == null || project.Compilation == null)
        {
            return Explain(
                result,
                "The type " + result.Id + " belongs to no project this session loaded.",
                projects);
        }

        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        result.Signature = _services.SymbolFormat.Compact(type);
        result.Kind = _services.SymbolFormat.KindOf(type);

        var files = new List<string>();
        var members = new List<MemberEntry>();
        foreach (var member in type.GetMembers())
        {
            // A compiler-generated member is not something a reader of the source can open: it has no
            // file, and naming it would fill the answer with accessors of the properties beside them.
            if (member.IsImplicitlyDeclared)
            {
                continue;
            }

            var declaration = _symbols.DeclarationNodes(member).FirstOrDefault();
            if (declaration == null)
            {
                continue;
            }

            var lineSpan = declaration.GetLocation().GetLineSpan();
            var file = _services.Paths.Relative(baseDirectory, lineSpan.Path);
            if (!files.Contains(file))
            {
                files.Add(file);
            }

            members.Add(new MemberEntry
            {
                Id = DocumentationCommentId.CreateDeclarationId(member.OriginalDefinition) ?? string.Empty,
                Name = member.Name,
                Kind = _services.SymbolFormat.KindOf(member),
                Signature = _services.SymbolFormat.Compact(member),
                Accessibility = _services.SymbolFormat.AccessibilityOf(member.DeclaredAccessibility),
                File = file,
                Span = ToSpan(lineSpan),
                IsStatic = member.IsStatic,
                IsAbstract = member.IsAbstract,
                IsVirtual = member.IsVirtual,
                IsOverride = member.IsOverride,
                IsObsolete = HasObsolete(member),
                Documentation = _services.XmlDocumentation.Sentence(
                    _services.DocumentationReader.Read(member, project.Compilation, cancellationToken).Render())
            });
        }

        // The order of the declaration, not the order of the compiler: a reader walks the type the way its
        // source does, and two partial files are ordered by path so a second call lists them the same way.
        members.Sort((left, right) =>
        {
            var byFile = string.CompareOrdinal(left.File, right.File);
            return byFile != 0 ? byFile : CompareSpans(left.Span, right.Span);
        });

        files.Sort(StringComparer.Ordinal);
        result.Files = files.ToArray();
        result.Count = members.Count;

        return Page(
            projects,
            result,
            members.Select(member => (member.Id + "|" + member.Span, Info: (object)member)).ToList(),
            limit,
            cursor,
            (answer, page) => answer.Members = page.Cast<MemberEntry>().ToArray());
    }

    public DataFlowResult DataFlow(string file, int startLine, int endLine, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new DataFlowResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so no flow can be analyzed: the analysis reads a bound "
                + "method body. Call session_load first.",
                projects);
        }

        if (startLine <= 0 || endLine < startLine)
        {
            throw new ArgumentException("A range names two 1-based lines, and its last line is not before its first.");
        }

        if (!Locate(result.File, startLine, 1, projects, out var project, out var model, out _))
        {
            return Explain(
                result,
                "No loaded project compiles a file named '" + result.File + "', or the range starts past its last "
                + "line. The answer names no flow rather than guessing one from a similar place.",
                projects);
        }

        var text = model.SyntaxTree.GetText();
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        result.File = _services.Paths.Relative(baseDirectory, model.SyntaxTree.FilePath);
        if (endLine > text.Lines.Count)
        {
            endLine = text.Lines.Count;
        }

        // The range is widened to the statements that hold it: a data-flow analysis is defined over a
        // statement, and a caller that names half of one means the whole of it. The smallest statement
        // that contains the whole range is the one analyzed, so a range of three lines is one block and
        // not the first statement of it.
        var span = TextSpan.FromBounds(text.Lines[startLine - 1].Start, text.Lines[endLine - 1].End);
        var root = model.SyntaxTree.GetRoot();
        var expressions = root.DescendantNodes().OfType<ArrowExpressionClauseSyntax>()
            .Where(arrow => arrow.Span.IntersectsWith(span)).ToArray();
        if (expressions.Count(arrow => arrow.Parent is MemberDeclarationSyntax or AccessorDeclarationSyntax) > 1)
        {
            result.Code = "ambiguous_region";
            result.NextAction = "select_one_expression";
            result.Reason = "The range spans multiple expression bodies. Select one member at a time.";
            return Mark(projects, result);
        }
        SyntaxNode? region = Smallest(root, span);
        if (region == null && expressions.Length == 1) region = expressions[0].Expression;
        if (region == null)
        {
            result.Region = SpanOf(text.Lines[startLine - 1], text.Lines[endLine - 1]);
            result.Reason = "The range holds no statement of a method body, so it has no flow to report. Name the "
                            + "lines of a statement.";
            return Mark(projects, result);
        }

        result.Region = ToSpan(region.GetLocation().GetLineSpan());
        var member = region.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        if (member != null)
        {
            var symbol = model.GetDeclaredSymbol(member);
            if (symbol != null)
            {
                result.Member = DocumentationCommentId.CreateDeclarationId(symbol.OriginalDefinition) ?? string.Empty;
                result.MemberSignature = _services.SymbolFormat.Compact(symbol);
            }
        }

        var flow = region is ExpressionSyntax expression
            ? model.AnalyzeDataFlow(expression) : model.AnalyzeDataFlow((StatementSyntax)region);
        if (flow == null || !flow.Succeeded)
        {
            result.Reason = "The compiler could not analyze the flow of this region, which happens when the code "
                            + "around it is incomplete. Fix the errors of the file and ask again.";
            return Mark(projects, result);
        }

        var variables = new List<VariableEntry>();
        var written = new HashSet<ISymbol>(flow.WrittenInside, SymbolEqualityComparer.Default);
        var read = new HashSet<ISymbol>(flow.ReadInside, SymbolEqualityComparer.Default);
        foreach (var symbol in Distinct(flow.ReadInside, flow.WrittenInside))
        {
            var isRead = read.Contains(symbol);
            var isWritten = written.Contains(symbol);
            variables.Add(new VariableEntry
            {
                Name = symbol.Name,
                Type = TypeOf(symbol),
                Use = isRead && isWritten ? "readWrite" : isRead ? "read" : "write",
                AlwaysWritten = flow.AlwaysAssigned.Contains(symbol, SymbolEqualityComparer.Default),
                ReadBeforeWrite = isRead && isWritten && flow.DataFlowsIn.Contains(symbol, SymbolEqualityComparer.Default)
            });
        }

        variables.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        result.Variables = variables.ToArray();
        result.Captured = Names(flow.Captured);
        result.Returns = ReturnTypes(region, model);

        // Reachability is a property of the control flow and not of the data flow, so it is asked of the
        // analysis that owns it instead of inferred from the returned values.
        if (region is ExpressionSyntax body)
        {
            result.Throws = body is ThrowExpressionSyntax;
            result.ReturnsOnAllPaths = !result.Throws;
            return Mark(projects, result);
        }
        var control = model.AnalyzeControlFlow((StatementSyntax)region);
        result.ReturnsOnAllPaths = control is { Succeeded: true, EndPointIsReachable: false };
        result.Unreachable = control is { Succeeded: true, StartPointIsReachable: false };
        result.Throws = region.DescendantNodes().OfType<ThrowStatementSyntax>().Any();

        return Mark(projects, result);
    }

    /// <summary>
    /// The smallest statement of a tree that contains the whole range, or the first statement that
    /// intersects it when none contains it whole. A range of one line inside a body therefore answers
    /// with that line, and a range of several lines answers with the block that holds them.
    /// </summary>
    private static StatementSyntax? Smallest(SyntaxNode root, TextSpan range)
    {
        StatementSyntax? inside = null;
        StatementSyntax? overlapping = null;
        foreach (var node in root.DescendantNodes())
        {
            if (node is not StatementSyntax statement)
            {
                continue;
            }

            if (statement.SpanStart <= range.Start && statement.Span.End >= range.End
                && (inside == null || statement.Span.Length < inside.Span.Length))
            {
                inside = statement;
            }

            if (overlapping == null && statement.Span.IntersectsWith(range))
            {
                overlapping = statement;
            }
        }

        return inside ?? overlapping;
    }

    /// <summary>
    /// The types the statements of a region return, as the compiler spells them. A return without an
    /// expression is the <c>void</c> of the method and names no type of its own.
    /// </summary>
    private string[] ReturnTypes(SyntaxNode region, SemanticModel model)
    {
        if (region is ExpressionSyntax expression)
        {
            var info = model.GetTypeInfo(expression);
            var value = info.ConvertedType ?? info.Type;
            return expression is ThrowExpressionSyntax || value == null || value.SpecialType == SpecialType.System_Void
                ? [] : [_services.SymbolFormat.Compact(value)];
        }

        var types = new List<string>();
        foreach (var statement in region.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>())
        {
            if (statement.Expression == null)
            {
                continue;
            }

            var type = model.GetTypeInfo(statement.Expression).Type;
            if (type == null)
            {
                continue;
            }

            var text = _services.SymbolFormat.Compact(type);
            if (text.Length > 0 && !types.Contains(text))
            {
                types.Add(text);
            }
        }

        types.Sort(StringComparer.Ordinal);
        return types.ToArray();
    }

    /// <summary>A span of the map built from the first and the last line of a range of a text.</summary>
    private static string SpanOf(TextLine first, TextLine last) =>
        (first.LineNumber + 1).ToString(CultureInfo.InvariantCulture)
        + ":1-" + (last.LineNumber + 1).ToString(CultureInfo.InvariantCulture)
        + ":" + (last.Span.Length + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The type a declaration of a variable carries: a local, a parameter, a field or a property. A
    /// range variable has no type of its own in the answer, and an empty string says so.
    /// </summary>
    private string TypeOf(ISymbol symbol) => symbol switch
    {
        ILocalSymbol local => _services.SymbolFormat.Compact(local.Type),
        IParameterSymbol parameter => _services.SymbolFormat.Compact(parameter.Type),
        IFieldSymbol field => _services.SymbolFormat.Compact(field.Type),
        IPropertySymbol property => _services.SymbolFormat.Compact(property.Type),
        _ => string.Empty
    };

    /// <summary>
    /// The expression whose type answers a question about a position: the call itself when the position
    /// holds the name of a method, and the expression the position resolved at otherwise. A position in a
    /// declaration holds no expression, and <c>null</c> says so instead of casting a statement to one.
    /// </summary>
    private static ExpressionSyntax? Value(SyntaxNode node)
    {
        if (node is SimpleNameSyntax
            && node.Parent is InvocationExpressionSyntax invocation
            && invocation.Expression == node)
        {
            return invocation;
        }

        return node as ExpressionSyntax;
    }

    /// <summary>A kind of a type in the words of the answer, from the kinds the map already names.</summary>
    private static string Describe(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol => "array",
        IPointerTypeSymbol => "pointer",
        ITypeParameterSymbol => "typeparameter",
        IDynamicTypeSymbol => "dynamic",
        INamedTypeSymbol named => named.TypeKind switch
        {
            TypeKind.Class => named.IsRecord ? "record" : "class",
            TypeKind.Struct => named.IsRecord ? "recordstruct" : "struct",
            TypeKind.Interface => "interface",
            TypeKind.Enum => "enum",
            TypeKind.Delegate => "delegate",
            _ => named.TypeKind.ToString().ToLowerInvariant()
        },
        _ => type.TypeKind.ToString().ToLowerInvariant()
    };

    /// <summary>The type a documentation id names, among the projects this session holds.</summary>
    private static INamedTypeSymbol? ResolveType(string id, IReadOnlyList<LoadedProject> projects)
    {
        if (id.Length == 0)
        {
            return null;
        }

        INamedTypeSymbol? fallback = null;
        foreach (var project in projects)
        {
            if (project.Compilation == null)
            {
                continue;
            }

            var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(id, project.Compilation);
            if (symbol is not INamedTypeSymbol named)
            {
                continue;
            }

            var original = named.OriginalDefinition;
            if (IsDeclaredIn(original, project))
            {
                return original;
            }

            fallback ??= original;
        }

        return fallback;
    }

    /// <summary>
    /// True when a symbol was declared in the sources of a project and not only seen through a reference
    /// to it. A referencing compilation binds a declaration of its dependency to a symbol of its own, so
    /// comparing that symbol with the types of the declaring compilation silently matches nothing.
    /// </summary>
    private static bool IsDeclaredIn(ISymbol symbol, LoadedProject project) =>
        project.Compilation != null
        && string.Equals(symbol.ContainingAssembly?.Name, project.AssemblyName, StringComparison.OrdinalIgnoreCase)
        && symbol.Locations.Any(location => location.IsInSource
                                            && project.Compilation.ContainsSyntaxTree(location.SourceTree!));

    /// <summary>The project whose compilation declares the type, or <c>null</c> when none does.</summary>
    private static LoadedProject? ProjectOf(ISymbol symbol, IReadOnlyList<LoadedProject> projects)
    {
        var assembly = symbol.ContainingAssembly?.Name ?? string.Empty;
        foreach (var project in projects)
        {
            if (string.Equals(project.AssemblyName, assembly, StringComparison.OrdinalIgnoreCase))
            {
                return project;
            }
        }

        return null;
    }

    /// <summary>True when a declaration carries <c>[Obsolete]</c>, which the map records as <c>isObsolete</c>.</summary>
    private static bool HasObsolete(ISymbol symbol)
    {
        foreach (var attribute in symbol.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The declarations a region touches, once each: a variable read in one statement and written in
    /// another is one variable with two uses, not two entries of an answer.
    /// </summary>
    private static List<ISymbol> Distinct(
        System.Collections.Immutable.ImmutableArray<ISymbol> read,
        System.Collections.Immutable.ImmutableArray<ISymbol> written)
    {
        var found = new List<ISymbol>();
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var symbol in read)
        {
            if (seen.Add(symbol))
            {
                found.Add(symbol);
            }
        }

        foreach (var symbol in written)
        {
            if (seen.Add(symbol))
            {
                found.Add(symbol);
            }
        }

        return found;
    }

    /// <summary>The names of a set of declarations, in ordinal order and without a duplicate.</summary>
    private static string[] Names(System.Collections.Immutable.ImmutableArray<ISymbol> symbols)
    {
        var names = new List<string>();
        foreach (var symbol in symbols)
        {
            if (!names.Contains(symbol.Name))
            {
                names.Add(symbol.Name);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names.ToArray();
    }

    /// <summary>
    /// One page of a list answer, cut by the count a caller asked for and by the budget of characters of
    /// the run. It pages the same way the tools of the map do, so one cursor continues both.
    /// </summary>
    private T Page<T>(
        IReadOnlyList<LoadedProject> projects,
        T result,
        List<(string Key, object Info)> records,
        int limit,
        string? cursor,
        Action<T, List<object>> assign)
        where T : IPagedResult, IAnswered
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

        return Mark(projects, result);
    }

    /// <summary>
    /// The characters of one answer as the client receives them: the whole serialized answer, envelope
    /// included, in the shape the tool writes it.
    /// </summary>
    private static int TextLength<T>(T answer) => JsonSerializer.Serialize(answer, Json).Length;

    /// <summary>The order of two spans of the map, which is the order of their first line and column.</summary>
    private static int CompareSpans(string left, string right)
    {
        var leftStart = left.Split('-')[0].Split(':');
        var rightStart = right.Split('-')[0].Split(':');
        if (leftStart.Length != 2 || rightStart.Length != 2)
        {
            return string.CompareOrdinal(left, right);
        }

        var byLine = int.Parse(leftStart[0], CultureInfo.InvariantCulture)
            .CompareTo(int.Parse(rightStart[0], CultureInfo.InvariantCulture));
        return byLine != 0
            ? byLine
            : int.Parse(leftStart[1], CultureInfo.InvariantCulture)
                .CompareTo(int.Parse(rightStart[1], CultureInfo.InvariantCulture));
    }

    /// <summary>A span in the one shape the map and every answer of a session use.</summary>
    private static string ToSpan(FileLinePositionSpan span) =>
        (span.StartLinePosition.Line + 1).ToString(CultureInfo.InvariantCulture)
        + ":" + (span.StartLinePosition.Character + 1).ToString(CultureInfo.InvariantCulture)
        + "-" + (span.EndLinePosition.Line + 1).ToString(CultureInfo.InvariantCulture)
        + ":" + (span.EndLinePosition.Character + 1).ToString(CultureInfo.InvariantCulture);

    public UsingsResult Usings(string file, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new UsingsResult
        {
            Root = _session.Root,
            File = file,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so the using directives of a file cannot be judged: both the "
                + "names it misses and the ones it does not need are compiler findings. Call session_load first.",
                projects);
        }

        if (!FindTree(result.File, projects, out var project, out var tree))
        {
            return Explain(
                result,
                "No loaded project compiles a file named '" + result.File + "'. A using does not exist outside a "
                + "compilation: name the path as the session spells it, or load the project that holds it.",
                projects);
        }

        var compilation = project.Compilation!;
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        result.File = _services.Paths.Relative(baseDirectory, tree.FilePath);

        var declared = new List<UsingEntry>();
        if (tree.GetRoot() is CompilationUnitSyntax unit)
        {
            foreach (var directive in unit.Usings)
            {
                declared.Add(EntryOf(directive));
            }
        }

        result.Declared = declared.ToArray();

        // The compiler reports both what a file misses and what it imports without using. A hidden
        // diagnostic is kept here on purpose: CS8019 is the one an answer about usings is made of.
        var model = _models.Get(compilation, tree);
        var unnecessary = new List<UsingEntry>();
        var unresolved = new List<UnresolvedName>();
        foreach (var diagnostic in model.GetDiagnostics(cancellationToken: cancellationToken))
        {
            var id = diagnostic.Id;
            if (id == "CS8019")
            {
                unnecessary.Add(EntryOf(diagnostic, tree));
                continue;
            }

            if (id is not ("CS0246" or "CS0103") || !diagnostic.Location.IsInSource)
            {
                continue;
            }

            unresolved.Add(UnresolvedOf(diagnostic, compilation, tree, cancellationToken));
        }

        result.Unnecessary = unnecessary.ToArray();
        result.Unresolved = unresolved.ToArray();
        result.Reason = "The declared directives come from the syntax of the file, the unnecessary ones and the "
                        + "unresolved names from the compiler. A candidate is proven when importing its namespace "
                        + "makes the compiler stop reporting the name; only then is it something to apply.";

        return Mark(projects, result);
    }

    /// <summary>One directive as the answer spells it, from the syntax of the file.</summary>
    private UsingEntry EntryOf(UsingDirectiveSyntax directive)
    {
        var entry = new UsingEntry
        {
            Namespace = directive.NamespaceOrType.ToString(),
            Alias = directive.Alias?.Name.Identifier.ValueText ?? string.Empty,
            IsStatic = directive.StaticKeyword.Value != null,
            IsGlobal = directive.GlobalKeyword.Value != null,
            Span = ToSpan(directive.GetLocation().GetLineSpan())
        };

        return entry;
    }

    /// <summary>One directive a diagnostic points at, read from the text the diagnostic covers.</summary>
    private static UsingEntry EntryOf(Diagnostic diagnostic, SyntaxTree tree) =>
        new()
        {
            Namespace = Text(diagnostic, tree),
            Span = ToSpan(diagnostic.Location.GetLineSpan()),
            Alias = string.Empty,
            IsStatic = false,
            IsGlobal = false
        };

    /// <summary>A name the compiler could not bind, with the namespaces that declare a type of that name.</summary>
    private UnresolvedName UnresolvedOf(
        Diagnostic diagnostic,
        CSharpCompilation compilation,
        SyntaxTree tree,
        CancellationToken cancellationToken)
    {
        var name = Text(diagnostic, tree);
        var line = diagnostic.Location.GetLineSpan().StartLinePosition.Line;
        var text = tree.GetText();

        var result = new UnresolvedName
        {
            Name = name,
            Id = diagnostic.Id,
            Span = ToSpan(diagnostic.Location.GetLineSpan()),
            Text = line < text.Lines.Count ? text.Lines[line].ToString().Trim() : string.Empty
        };

        var candidates = new List<UsingCandidate>();
        if (name.Length == 0)
        {
            return result;
        }

        var before = Unbound(compilation, tree, name, cancellationToken);
        foreach (var type in Types(compilation, name))
        {
            var space = _services.SymbolFormat.NamespaceOf(type);
            if (space.Length == 0 || candidates.Any(item => item.Namespace == space))
            {
                continue;
            }

            candidates.Add(new UsingCandidate
            {
                Namespace = space,
                Type = _services.SymbolFormat.Compact(type),
                Resolves = Proves(compilation, tree, space, name, before, cancellationToken)
            });

            // A name of a common word lives in many namespaces, and proving every one of them recompiles
            // the whole tree. The first few that the compiler accepts are what a caller can act on.
            if (candidates.Count >= 5)
            {
                break;
            }
        }

        // Proven suggestions first, then the name of the type: a caller reads the answer top to bottom.
        candidates.Sort((left, right) =>
        {
            var byProof = right.Resolves.CompareTo(left.Resolves);
            return byProof != 0 ? byProof : string.CompareOrdinal(left.Namespace, right.Namespace);
        });

        result.Candidates = candidates.ToArray();
        return result;
    }

    /// <summary>
    /// True when importing a namespace makes the compiler stop reporting a name. The tree is rebuilt with
    /// the directive added, which is what a preview would write: the suggestion is proved and not guessed.
    /// </summary>
    private static bool Proves(
        CSharpCompilation compilation,
        SyntaxTree tree,
        string space,
        string name,
        int before,
        CancellationToken cancellationToken)
    {
        if (tree.GetRoot() is not CompilationUnitSyntax unit)
        {
            return false;
        }

        var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(space));
        var updated = unit.AddUsings(directive);
        var replaced = compilation.ReplaceSyntaxTree(tree, updated.SyntaxTree);
        return Unbound(replaced, updated.SyntaxTree, name, cancellationToken) < before;
    }

    /// <summary>How many times the compiler reports a name as unbound in one tree.</summary>
    private static int Unbound(Compilation compilation, SyntaxTree tree, string name, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var diagnostic in compilation.GetSemanticModel(tree)
                     .GetDiagnostics(cancellationToken: cancellationToken))
        {
            if (diagnostic.Id is "CS0246" or "CS0103"
                && diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains(name, StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>The types of a name the compilation references, across every namespace of every assembly.</summary>
    private static List<INamedTypeSymbol> Types(Compilation compilation, string name)
    {
        var found = new List<INamedTypeSymbol>();
        foreach (var candidate in All(compilation.GlobalNamespace))
        {
            if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
            {
                found.Add(candidate);
            }
        }

        found.Sort((left, right) =>
            string.CompareOrdinal(left.ToDisplayString(), right.ToDisplayString()));
        return found;
    }

    /// <summary>Every type of a namespace and of the namespaces inside it.</summary>
    private static IEnumerable<INamedTypeSymbol> All(INamespaceSymbol space)
    {
        foreach (var member in space.GetMembers())
        {
            if (member is INamespaceSymbol nested)
            {
                foreach (var inner in All(nested))
                {
                    yield return inner;
                }

                continue;
            }

            if (member is INamedTypeSymbol type)
            {
                yield return type;
            }
        }
    }

    /// <summary>The text a diagnostic covers in its tree, trimmed.</summary>
    private static string Text(Diagnostic diagnostic, SyntaxTree tree)
    {
        if (!diagnostic.Location.IsInSource)
        {
            return string.Empty;
        }

        var span = diagnostic.Location.SourceSpan;
        var text = tree.GetText();
        return span.End <= text.Length ? text.ToString(span).Trim() : string.Empty;
    }

    /// <summary>The project and tree that compile a file named by a caller.</summary>
    private bool FindTree(string file, IReadOnlyList<LoadedProject> projects, out LoadedProject project, out SyntaxTree tree)
    {
        foreach (var loaded in projects)
        {
            var baseDirectory = loaded.Request?.BaseDirectory ?? _session.Root;
            foreach (var candidate in loaded.Compilation!.SyntaxTrees)
            {
                if (IsFile(baseDirectory, candidate, file))
                {
                    project = loaded;
                    tree = candidate;
                    return true;
                }
            }
        }

        project = null!;
        tree = null!;
        return false;
    }

    public CallGraphResult CallGraph(string id, int depth, CancellationToken cancellationToken = default, string direction = "outgoing")
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new CallGraphResult
        {
            Root = _session.Root,
            Id = id,
            Depth = depth < 1 ? 1 : Math.Min(depth, MaximumDepth),
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so no call can be followed: a call exists only in a bound "
                + "body. Call session_load first.",
                projects);
        }

        var target = Resolve(result.Id, projects);
        if (target == null)
        {
            return Explain(
                result,
                "The declaration " + result.Id + " belongs to no project this session loaded, so the calls it makes "
                + "are unknown.",
                projects);
        }

        result.Signature = _services.SymbolFormat.Compact(target);

        if (direction is not ("outgoing" or "incoming" or "both"))
            return Explain(result, "Direction must be outgoing, incoming or both.", projects);

        var calls = new List<CallEntry>();
        if (direction != "incoming")
        {
            var pending = new Queue<(ISymbol Member, int Depth)>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { result.Id };
            pending.Enqueue((target, 0));
            while (pending.TryDequeue(out var next))
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var call in CallsOf(next.Member, projects))
                {
                    if (next.Depth == result.Depth) { result.Truncated = true; break; }
                    call.Entry.Depth = next.Depth + 1;
                    calls.Add(call.Entry);
                    if (call.Symbol != null && visited.Add(call.Entry.Callee))
                        pending.Enqueue((Resolve(call.Entry.Callee, projects) ?? call.Symbol, call.Entry.Depth));
                }
            }
        }

        if (direction != "outgoing")
        {
            var incoming = new Dictionary<string, List<CallEntry>>(StringComparer.Ordinal);
            foreach (var project in projects)
            foreach (var member in TypesOf(project).SelectMany(type => type.GetMembers()).Distinct(SymbolEqualityComparer.Default))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (member.IsImplicitlyDeclared) continue;
                foreach (var call in CallsOf(member, projects))
                {
                    if (!incoming.TryGetValue(call.Entry.Callee, out var edges))
                        incoming[call.Entry.Callee] = edges = new List<CallEntry>();
                    edges.Add(call.Entry);
                }
            }

            var pending = new Queue<(string Id, int Depth)>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { result.Id };
            pending.Enqueue((result.Id, 0));
            while (pending.TryDequeue(out var next))
            {
                if (!incoming.TryGetValue(next.Id, out var edges)) continue;
                if (next.Depth == result.Depth) { result.Truncated = true; continue; }
                foreach (var edge in edges)
                {
                    edge.Depth = next.Depth + 1;
                    calls.Add(edge);
                    if (visited.Add(edge.Caller)) pending.Enqueue((edge.Caller, edge.Depth));
                }
            }
            calls = calls.DistinctBy(edge => (edge.File, edge.Span, edge.Caller, edge.Callee)).ToList();
        }

        calls.Sort((left, right) =>
        {
            var byDepth = left.Depth.CompareTo(right.Depth);
            return byDepth != 0 ? byDepth : string.CompareOrdinal(left.Callee, right.Callee);
        });

        result.Calls = calls.ToArray();
        result.Count = Distinct(calls);
        result.Reason = "The calls come from the operation tree the compiler built for each body, so an overload "
                        + "is the one that binds. A call whose target is not in this repository is reported and not "
                        + "followed, and a call made by reflection is not one of them.";

        return Mark(projects, result);
    }

    public OverridesResult Overrides(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new OverridesResult
        {
            Root = _session.Root,
            Id = id,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain(
                result,
                "No project of this session is loaded, so the implementations of " + result.Id + " are unknown. Call "
                + "session_load first.",
                projects);
        }

        var target = Resolve(result.Id, projects);
        if (target == null)
        {
            return Explain(
                result,
                "The declaration " + result.Id + " belongs to no project this session loaded, so nothing is known "
                + "about what implements it.",
                projects);
        }

        result.Signature = _services.SymbolFormat.Compact(target);
        result.Kind = _services.SymbolFormat.KindOf(target);
        result.IsAbstractOrInterface = target.IsAbstract
                                       || target.ContainingType?.TypeKind == TypeKind.Interface;

        var entries = new List<OverrideEntry>();
        var seen = new HashSet<(string Id, string Relation)>();
        foreach (var project in projects)
        {
            // Bind in the consumer compilation. Its referenced assembly symbols need not
            // be reference-equal to the symbols from the producer compilation.
            var local = DocumentationCommentId.GetFirstSymbolForDeclarationId(result.Id, project.Compilation!);
            if (local == null || local.ContainingAssembly?.Name != target.ContainingAssembly?.Name) continue;
            foreach (var type in TypesOf(project))
            {
                if (target is INamedTypeSymbol)
                {
                    AddType(entries, seen, type, local, project);
                }
                else
                {
                    foreach (var member in type.GetMembers())
                    {
                        AddMember(entries, seen, member, local, project);
                    }
                }
            }
        }

        // The other direction of the same relation: a member that overrides one is asked what it
        // overrides, which is the same fact read from the other end.
        foreach (var other in OverriddenBy(target))
        {
            AddOther(entries, seen, other, projects, target is INamedTypeSymbol ? "implemented" : "overridden");
        }

        entries.Sort((left, right) =>
        {
            var byRelation = string.CompareOrdinal(left.Relation, right.Relation);
            return byRelation != 0 ? byRelation : string.CompareOrdinal(left.Id, right.Id);
        });

        result.Entries = entries.ToArray();
        result.Reason = result.Entries.Length == 0
            ? "No member of the loaded projects implements or overrides this declaration. A type from a package "
              + "is implemented outside this repository, and that is not part of this answer."
            : "The relations come from the symbol table of the compiler, so two overloads of one name are told "
              + "apart. An implementation in a project this session did not load is not here.";

        return Mark(projects, result);
    }

    /// <summary>
    /// The calls one member makes, each with the symbol it reaches so the walk can continue from it. The
    /// operation tree is used and not the syntax: it is the compiler's statement of what a call reaches,
    /// so an overload is resolved and a call through a delegate is not invented as one.
    /// </summary>
    private List<(CallEntry Entry, ISymbol? Symbol)> CallsOf(ISymbol member, IReadOnlyList<LoadedProject> projects)
    {
        var calls = new List<(CallEntry, ISymbol?)>();
        var project = ProjectOf(member, projects);
        if (project?.Compilation == null)
        {
            return calls;
        }

        var compilation = project.Compilation;
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        foreach (var reference in member.DeclaringSyntaxReferences)
        {
            var tree = reference.SyntaxTree;
            if (!compilation.ContainsSyntaxTree(tree))
            {
                continue;
            }

            var node = reference.GetSyntax();
            var model = _models.Get(compilation, tree);
            var body = Body(node);
            if (body == null)
            {
                continue;
            }

            var root = model.GetOperation(body);
            if (root == null)
            {
                continue;
            }

            foreach (var operation in Invocations(root))
            {
                var callee = operation.TargetMethod;
                var entry = new CallEntry
                {
                    Caller = DocumentationCommentId.CreateDeclarationId(member.OriginalDefinition) ?? string.Empty,
                    CallerSignature = _services.SymbolFormat.Compact(member),
                    Callee = DocumentationCommentId.CreateDeclarationId((callee.ReducedFrom ?? callee).OriginalDefinition) ?? string.Empty,
                    CalleeSignature = _services.SymbolFormat.Compact(callee),
                    IsLocal = callee.Locations.Any(location => location.IsInSource)
                };

                var location = operation.Syntax.GetLocation().GetLineSpan();
                entry.File = _services.Paths.Relative(baseDirectory, location.Path);
                entry.Span = ToSpan(location);
                calls.Add((entry, entry.IsLocal ? callee.OriginalDefinition : null));
            }
        }

        return calls;
    }

    /// <summary>
    /// Every call of an operation tree. The tree is walked by its own children, because the compiler
    /// offers no enumeration of descendants for an operation and a call can sit in an argument of another
    /// one.
    /// </summary>
    private static IEnumerable<IInvocationOperation> Invocations(IOperation operation)
    {
        if (operation is IInvocationOperation invocation)
        {
            yield return invocation;
        }

        foreach (var child in operation.ChildOperations)
        {
            foreach (var nested in Invocations(child))
            {
                yield return nested;
            }
        }
    }

    /// <summary>The body of a member: the token a block, an expression body or an accessor has, or none.</summary>
    private static SyntaxNode? Body(SyntaxNode node) => node switch
    {
        BaseMethodDeclarationSyntax method => (SyntaxNode?)method.Body ?? method.ExpressionBody,
        AccessorDeclarationSyntax accessor => (SyntaxNode?)accessor.Body ?? accessor.ExpressionBody,
        PropertyDeclarationSyntax property => (SyntaxNode?)property.ExpressionBody ?? property.AccessorList,
        ArrowExpressionClauseSyntax arrow => arrow.Expression,
        _ => node.ChildNodes().FirstOrDefault(child => child is BlockSyntax)
    };

    /// <summary>How many edges one answer of a call graph follows at most.</summary>
    private const int MaximumDepth = 5;

    /// <summary>The distinct callees of an answer, which is what a caller has to check before a change.</summary>
    private static int Distinct(IReadOnlyList<CallEntry> calls)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var call in calls)
        {
            ids.Add(call.Callee);
        }

        return ids.Count;
    }

    /// <summary>Every type a project declares, including the nested ones.</summary>
    private IEnumerable<INamedTypeSymbol> TypesOf(LoadedProject project)
    {
        foreach (var tree in project.Compilation!.SyntaxTrees)
        {
            var model = _models.Get(project.Compilation!, tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is { } type)
                {
                    yield return type;
                }
            }
        }
    }

    /// <summary>True when two members are the same member of two compilations.</summary>
    private static bool IsSameMember(ISymbol candidate, ISymbol target) =>
        (candidate.Name == target.Name || ExplicitImplementations(candidate).Any(m => m.Name == target.Name))
        && candidate.Kind == target.Kind
        && (candidate is not IMethodSymbol method || target is not IMethodSymbol other || method.Arity == other.Arity);

    /// <summary>
    /// Adds the members of a type that implement or override the target. The compiler answers both
    /// questions: <c>FindImplementationForInterfaceMember</c> for an interface member and the overridden
    /// member for a base one, so two overloads of one name are told apart.
    /// </summary>
    private void AddMember(
        List<OverrideEntry> entries,
        HashSet<(string Id, string Relation)> seen,
        ISymbol member,
        ISymbol target,
        LoadedProject project)
    {
        if (!IsSameMember(member, target))
        {
            return;
        }

        var relation = string.Empty;
        if (target.ContainingType is { TypeKind: TypeKind.Interface })
        {
            var implementation = member.ContainingType?.FindImplementationForInterfaceMember(target);
            if (implementation != null && SymbolEqualityComparer.Default.Equals(implementation, member))
            {
                relation = ExplicitImplementations(member).Any(candidate =>
                    SymbolEqualityComparer.Default.Equals(candidate.OriginalDefinition, target.OriginalDefinition))
                    ? "implements"
                    : "implementsImplicitly";
            }
        }

        if (relation.Length == 0 && Overridden(member) is { } overridden
            && SymbolEqualityComparer.Default.Equals(overridden.OriginalDefinition, target.OriginalDefinition))
        {
            relation = "overrides";
        }

        if (relation.Length > 0)
        {
            Add(entries, seen, member, project, relation);
        }
    }

    /// <summary>Adds a type that derives from or implements the target.</summary>
    private void AddType(
        List<OverrideEntry> entries,
        HashSet<(string Id, string Relation)> seen,
        INamedTypeSymbol type,
        ISymbol target,
        LoadedProject project)
    {
        if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, target.OriginalDefinition))
        {
            return;
        }

        if (target is INamedTypeSymbol { TypeKind: TypeKind.Interface }
            && type.AllInterfaces.Any(@interface => SymbolEqualityComparer.Default.Equals(
                @interface.OriginalDefinition, target.OriginalDefinition)))
        {
            Add(entries, seen, type, project, "implements");
            return;
        }

        if (type.BaseType != null
            && SymbolEqualityComparer.Default.Equals(type.BaseType.OriginalDefinition, target.OriginalDefinition))
        {
            Add(entries, seen, type, project, "derives");
        }
    }

    /// <summary>
    /// The interface members a declaration implements explicitly. The property belongs to the three kinds
    /// of member that can have it and not to <c>ISymbol</c>, so the three are listed here once instead of
    /// at every use.
    /// </summary>
    private static IEnumerable<ISymbol> ExplicitImplementations(ISymbol member) => member switch
    {
        IMethodSymbol method => method.ExplicitInterfaceImplementations,
        IPropertySymbol property => property.ExplicitInterfaceImplementations,
        IEventSymbol @event => @event.ExplicitInterfaceImplementations,
        _ => Array.Empty<ISymbol>()
    };

    /// <summary>The member a declaration overrides, or <c>null</c> when it overrides nothing.</summary>
    private static ISymbol? Overridden(ISymbol member) => member switch
    {
        IMethodSymbol method => method.OverriddenMethod,
        IPropertySymbol property => property.OverriddenProperty,
        IEventSymbol @event => @event.OverriddenEvent,
        _ => null
    };

    /// <summary>
    /// The declarations the target itself overrides or implements, which is the same relation read from
    /// the other end: a caller that asks about an override usually wants what it overrides.
    /// </summary>
    private static IEnumerable<ISymbol> OverriddenBy(ISymbol target)
    {
        if (Overridden(target) is { } overridden)
        {
            yield return overridden.OriginalDefinition;
        }

        switch (target)
        {
            case IMethodSymbol:
            case IPropertySymbol:
            case IEventSymbol:
                foreach (var implementation in ExplicitImplementations(target))
                {
                    yield return implementation.OriginalDefinition;
                }

                break;

            case INamedTypeSymbol type:
                if (type.BaseType != null)
                {
                    yield return type.BaseType.OriginalDefinition;
                }

                foreach (var implemented in type.Interfaces)
                {
                    yield return implemented.OriginalDefinition;
                }

                break;
        }
    }

    /// <summary>Adds the entry of a member that implements or overrides the target, once.</summary>
    private void Add(
        List<OverrideEntry> entries,
        HashSet<(string Id, string Relation)> seen,
        ISymbol member,
        LoadedProject project,
        string relation)
    {
        var id = DocumentationCommentId.CreateDeclarationId(member.OriginalDefinition) ?? string.Empty;
        if (!seen.Add((id, relation)))
        {
            return;
        }

        var declaration = _symbols.DeclarationNodes(member).FirstOrDefault();
        var baseDirectory = project.Request?.BaseDirectory ?? _session.Root;
        var file = string.Empty;
        var span = string.Empty;
        if (declaration != null)
        {
            var location = declaration.GetLocation().GetLineSpan();
            file = _services.Paths.Relative(baseDirectory, location.Path);
            span = ToSpan(location);
        }

        entries.Add(new OverrideEntry
        {
            Id = id,
            Signature = _services.SymbolFormat.Compact(member),
            Kind = _services.SymbolFormat.KindOf(member),
            Relation = relation,
            File = file,
            Span = span
        });
    }

    /// <summary>Adds the entry of a declaration the target itself overrides or implements, once.</summary>
    private void AddOther(
        List<OverrideEntry> entries,
        HashSet<(string Id, string Relation)> seen,
        ISymbol other,
        IReadOnlyList<LoadedProject> projects,
        string relation)
    {
        var id = DocumentationCommentId.CreateDeclarationId(other.OriginalDefinition) ?? string.Empty;
        if (!seen.Add((id, relation)))
        {
            return;
        }

        var project = ProjectOf(other, projects);
        var declaration = _symbols.DeclarationNodes(other).FirstOrDefault();
        var baseDirectory = project?.Request?.BaseDirectory ?? _session.Root;
        var file = string.Empty;
        var span = string.Empty;
        if (declaration != null)
        {
            var location = declaration.GetLocation().GetLineSpan();
            file = _services.Paths.Relative(baseDirectory, location.Path);
            span = ToSpan(location);
        }

        entries.Add(new OverrideEntry
        {
            Id = id,
            Signature = _services.SymbolFormat.Compact(other),
            Kind = _services.SymbolFormat.KindOf(other),
            Relation = relation,
            File = file,
            Span = span
        });
    }

    /// <summary>The declaration of an id among the compilations this session holds.</summary>
    private static ISymbol? Resolve(string id, IReadOnlyList<LoadedProject> projects)
    {
        if (id.Length == 0)
        {
            return null;
        }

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
            if (IsDeclaredIn(original, project))
            {
                return original;
            }

            fallback ??= original;
        }

        return fallback;
    }

    /// <summary>
    /// The project, model and node a 1-based position points into. A node is the token at the position
    /// and the expression it belongs to, so a caret on the name of a call answers with the call.
    /// </summary>
    private bool Locate(
        string file,
        int line,
        int column,
        IReadOnlyList<LoadedProject> projects,
        out LoadedProject project,
        out SemanticModel model,
        out SyntaxNode node)
    {
        foreach (var loaded in projects)
        {
            var compilation = loaded.Compilation!;
            var baseDirectory = loaded.Request?.BaseDirectory ?? _session.Root;
            foreach (var tree in compilation.SyntaxTrees)
            {
                if (!IsFile(baseDirectory, tree, file))
                {
                    continue;
                }

                var text = tree.GetText();
                if (line > text.Lines.Count)
                {
                    continue;
                }

                var position = text.Lines[line - 1].Start + Math.Min(column - 1, text.Lines[line - 1].Span.Length);
                var token = tree.GetRoot().FindToken(position);

                // A caret on the name of a call belongs to the call: the innermost expression around the
                // token is what a reader means by "this position", and the compiler binds it the same way
                // as the name alone. A name in a declaration has no expression around it and stays itself.
                var found = token.Parent;
                while (found != null && found is not ExpressionSyntax && found.Parent is ExpressionSyntax)
                {
                    found = found.Parent;
                }

                if (found == null)
                {
                    continue;
                }

                project = loaded;
                model = compilation.GetSemanticModel(tree);
                node = found;
                return true;
            }
        }

        project = null!;
        model = null!;
        node = null!;
        return false;
    }

    /// <summary>True when a tree of a session is the file a caller named, by its relative or absolute path.</summary>
    private bool IsFile(string baseDirectory, SyntaxTree tree, string file) =>
        string.Equals(_services.Paths.Relative(baseDirectory, tree.FilePath), file, StringComparison.OrdinalIgnoreCase)
        || string.Equals(tree.FilePath, file, StringComparison.OrdinalIgnoreCase);

    /// <summary>The reason a name bound to no single symbol, in the words of the answer.</summary>
    private static string Reason(CandidateReason reason) => reason switch
    {
        CandidateReason.Ambiguous => "ambiguous",
        CandidateReason.NotAnAttributeType => "notAnAttributeType",
        CandidateReason.OverloadResolutionFailure => "overloadResolutionFailure",
        CandidateReason.MemberGroup => "memberGroup",
        CandidateReason.LateBound => "lateBound",
        CandidateReason.Inaccessible => "inaccessible",
        CandidateReason.NotAValue => "notAValue",
        CandidateReason.NotAVariable => "notAVariable",
        CandidateReason.NotATypeOrNamespace => "notATypeOrNamespace",
        CandidateReason.WrongArity => "wrongArity",
        _ => reason.ToString()
    };

    /// <summary>A constant value as a reader spells it, in the invariant culture.</summary>
    private static string Render(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        bool flag => flag ? "true" : "false",
        char character => "'" + character + "'",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    /// <summary>
    /// An answer that carries a reason and no record, stamped like every other answer. A server that may
    /// not fall back to the map refuses such a question outright: the answer says that nothing was
    /// described instead of naming the level below the compilation.
    /// </summary>
    private T Explain<T>(T answer, string reason, IReadOnlyList<LoadedProject> projects)
        where T : IAnswered
    {
        answer.Tier = _session.MapFallback ? SessionTiers.Map : SessionTiers.Refused;
        answer.Reason = _session.MapFallback
            ? reason
            : reason + " This server was started with --no-map-fallback, so it refuses instead of describing "
                       + "the map of the last build.";
        return Mark(projects, answer);
    }

    /// <summary>
    /// Stamps an answer with the generation of the session and whether the code moved on since it was
    /// compiled. This is the same rule every answer of the server follows, kept here so a new answer
    /// cannot be added without the provenance.
    /// </summary>
    private T Mark<T>(IReadOnlyList<LoadedProject> projects, T answer)
        where T : IAnswered
    {
        answer.Generation = _session.Generation;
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
            answer.Reason = "A source file changed after this compilation was built, so this answer may describe "
                            + "code that is no longer on disk. Call session_load before trusting it.";
        }

        return answer;
    }
}
