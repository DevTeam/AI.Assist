using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AI.Assist.Mcp;

/// <summary>
/// The tools that answer what the compiler bound and what it would say about text that is not on disk.
/// </summary>
/// <remarks>
/// They are separate from the tools of the map on purpose. A question about a binding is not a question
/// about a declaration: the map of the last build cannot answer it, and neither can text, so these
/// tools read the compilation of the session and say so when the session holds none. They write
/// nothing, including the one that checks a caller's text: an edit is verified before it is written, not
/// after.
/// </remarks>
public sealed class SemanticTools
{
    /// <summary>
    /// What every description of this class says about <c>session</c>. One sentence, repeated per tool:
    /// a client reads the description of the tool it calls and not the description of its neighbour.
    /// </summary>
    private const string SessionHelp =
        " The parameter session names the directory to ask about: pass the id sessions_list reports, or omit "
        + "it when the server serves one directory.";

    /// <summary>
    /// How many records one answer of a list tool carries. The bound and its meaning are the ones the tools
    /// of the map use, so a caller reads one rule for the whole server.
    /// </summary>
    private const int DefaultLimit = 50;

    private const int MaxLimit = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IWorkspaceSessions _sessions;

    public SemanticTools(IWorkspaceSessions sessions)
    {
        _sessions = sessions;
    }

    public McpServerTool[] Create() =>
    [
        ResolveTool(), CheckTool(), TypeTool(), MembersTool(), DataFlowTool(), UsingsTool(), CallGraphTool(),
        OverridesTool(), UnusedTool()
    ];

    /// <summary>The calls the body of one member makes, followed to a depth.</summary>
    public CallToolResult CallGraph(
        string id,
        int depth = 2,
        string? session = null,
        CancellationToken cancellationToken = default, string direction = "outgoing") =>
        Answer(() => _sessions.ForQuery(session).Semantic.CallGraph(id, depth, cancellationToken, direction));

    /// <summary>What implements and what overrides one declaration.</summary>
    public CallToolResult Overrides(string id, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Semantic.Overrides(id, cancellationToken));

    /// <summary>What the compiler bound at a position of a file.</summary>
    public CallToolResult Resolve(
        string file,
        int line,
        int column,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Semantic.Resolve(file, line, column, cancellationToken));

    /// <summary>The problems of a file, over caller-supplied text when it is given.</summary>
    public CallToolResult Check(
        string file,
        string? text = null,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Semantic.Check(file, text, cancellationToken));

    /// <summary>The type of the expression at a position and the conversion its context applies.</summary>
    public CallToolResult Type(
        string file,
        int line,
        int column,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Semantic.Type(file, line, column, cancellationToken));

    /// <summary>The members a type declares, across every file of a partial type.</summary>
    public CallToolResult Members(
        string id,
        int limit = DefaultLimit,
        string? cursor = null,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Semantic.Members(id, Limit(limit), cursor, cancellationToken));

    /// <summary>What a range of statements reads, writes and captures.</summary>
    public CallToolResult DataFlow(
        string file,
        int startLine,
        int endLine,
        string? session = null,
        CancellationToken cancellationToken = default) =>
        Answer(() =>
            _sessions.ForQuery(session).Semantic.DataFlow(file, startLine, endLine, cancellationToken));

    /// <summary>The using directives of a file and the namespaces that would make its names bind.</summary>
    public CallToolResult Usings(string file, string? session = null, CancellationToken cancellationToken = default) =>
        Answer(() => _sessions.ForQuery(session).Semantic.Usings(file, cancellationToken));

    private McpServerTool ResolveTool() => McpServerTool.Create(
        Resolve,
        new McpServerToolCreateOptions
        {
            Name = "resolve_at",
            Title = "Resolve a position",
            Description =
                "Report what the compiler bound at a file, line and column, all 1-based: the symbol overload "
                + "resolution chose with its signature and span, the candidates it refused with the reason it "
                + "chose none, the full name an identifier is an alias of, and the constant an expression folds "
                + "to. It answers a different question from symbol_at, which names the declaration a position "
                + "sits in: this tool names what a name or a call means, which no text search and no map can "
                + "answer. It needs the compilation of the project, so call session_load first; without it the "
                + "answer says so." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool CheckTool() => McpServerTool.Create(
        Check,
        new McpServerToolCreateOptions
        {
            Name = "check_code",
            Title = "Check code before writing it",
            Description =
                "Report the errors and warnings of the compiler for one file, over the text a caller sends or, "
                + "when it sends none, over the file as it is on disk. A sent text is parsed and substituted "
                + "into the compilation the session holds, so an edit is checked before it is written and no "
                + "file changes. Each problem carries its rule id, severity, file, span and the text of its "
                + "line, and errors are counted separately. Only the compiler runs: an analyzer and a source "
                + "generator of the project add nothing here." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool TypeTool() => McpServerTool.Create(
        Type,
        new McpServerToolCreateOptions
        {
            Name = "infer_type",
            Title = "Infer the type of an expression",
            Description =
                "Report the type the compiler computed for the expression at a file, line and column, all "
                + "1-based, together with the type the context converts it to and the conversion applied: what "
                + "var stands for, what a lambda became, which implicit conversion an argument went through. A "
                + "signature of a declaration spells a declared type and never an inferred one, so this is the "
                + "question a map and a text search leave open. It needs the compilation of the project, so call "
                + "session_load first." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool MembersTool() => McpServerTool.Create(
        Members,
        new McpServerToolCreateOptions
        {
            Name = "members",
            Title = "Members of a type",
            Description =
                "List the members a type declares, by its documentation id: each with its kind, signature, "
                + "accessibility, the file and span it is written at, whether it is static, abstract, virtual or "
                + "an override, and the first sentence of its comment. Every file of a partial type is covered "
                + "and named in files, which outline cannot do because it lists one file. Compiler-generated and "
                + "implicitly declared members are left out: a reader opens the source and would not find them. "
                + "The list is paginated; pass nextCursor back as cursor to continue." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool DataFlowTool() => McpServerTool.Create(
        DataFlow,
        new McpServerToolCreateOptions
        {
            Name = "data_flow",
            Title = "What a region reads and writes",
            Description =
                "For expression bodies the region covers the expression and returns reports its converted type, empty for void or throw. Report what the statements of a line range read, write and capture, and how the region leaves "
                + "the flow of its method: each variable with its type and whether the region reads it, writes it "
                + "or both, which variables are captured from outside, the types the region returns, whether every "
                + "path returns, whether it is unreachable and whether it can throw. The range is widened to the "
                + "statements that hold it, because a data-flow analysis is defined over a statement. A question "
                + "about what a method changes is neither an edge nor a span, so no map and no text search answer "
                + "it. It needs the compilation of the project, so call session_load first." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool UsingsTool() => McpServerTool.Create(
        Usings,
        new McpServerToolCreateOptions
        {
            Name = "usings",
            Title = "Using directives of a file",
            Description =
                "Report the using directives a file declares, the ones the compiler reports as unnecessary, and "
                + "the names it uses without importing the namespace that declares them, each with the namespaces "
                + "that declare a type of that name. A candidate is proven when adding its namespace makes the "
                + "compiler stop reporting the name, and resolves says which candidates are proven; the rest are "
                + "names that merely match. The declared directives come from the syntax of the file and the rest "
                + "from the compiler, so call session_load first." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool UnusedTool() => McpServerTool.Create(Unused, new McpServerToolCreateOptions
    {
        Name = "find_unused_symbols", Title = "Find potentially unused private members",
        Description = "Find private methods, fields and properties without bound references in a loaded project. Reflection and generated code may use them. Never delete based only on this list.",
        ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true
    });

    private CallToolResult Unused(string project, int limit = 40, string? session = null, CancellationToken token = default) =>
        Answer(() =>
        {
            var lease = _sessions.ForQuery(session);
            var loaded = lease.Session.LoadedProjects.SingleOrDefault(p => p.Project == project)
                ?? throw new ArgumentException("Call session_load for this project first.");
            if (loaded.IsStale()) throw new InvalidOperationException("Project inputs changed. Call session_load.");
            var compilation = loaded.Compilation!;
            var used = new System.Collections.Generic.HashSet<ISymbol>(SymbolEqualityComparer.Default);
            var declared = new System.Collections.Generic.HashSet<ISymbol>(SymbolEqualityComparer.Default);
            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot(token).DescendantNodes())
                {
                    if (node is SimpleNameSyntax && model.GetSymbolInfo(node, token).Symbol is { } reference)
                        used.Add(((reference as IMethodSymbol)?.ReducedFrom ?? reference).OriginalDefinition);
                    if (node is MethodDeclarationSyntax or PropertyDeclarationSyntax or VariableDeclaratorSyntax
                        && model.GetDeclaredSymbol(node, token) is { DeclaredAccessibility: Accessibility.Private } member
                        && member is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IFieldSymbol or IPropertySymbol
                        && !member.IsOverride && member.GetAttributes().Length == 0)
                        declared.Add(member.OriginalDefinition);
                }
            }
            declared.ExceptWith(used);
            var items = declared.OrderBy(symbol => symbol.GetDocumentationCommentId(), StringComparer.Ordinal)
                .Take(Math.Clamp(limit, 1, 200)).Select(symbol => lease.Symbols.ToCard(symbol, loaded, token)).ToArray();
            return new { project, generation = lease.Session.Generation, count = declared.Count, truncated = declared.Count > items.Length, items };
        });

    private McpServerTool CallGraphTool() => McpServerTool.Create(
        CallGraph,
        new McpServerToolCreateOptions
        {
            Name = "call_graph",
            Title = "Calls to and from a member",
            Description =
                "Use direction outgoing (default), incoming for callers, or both. Follow a documentation id to a depth of "
                + "edges: each call carries the member it is written in, the member it reaches with its "
                + "signature, the file and span of the call, the depth it was reached at and whether the target "
                + "belongs to this repository. find_references answers who names a declaration and this answers "
                + "what a declaration reaches: the two are different directions of one graph and neither is in a "
                + "map, which holds no bodies. The calls come from the operation tree of the compiler, so an "
                + "overload is the one that binds; a call into a package is reported and not followed, and a call "
                + "made by reflection is not one of them. A depth over 5 is capped at 5, and the depth of the "
                + "answer reports the bound it used. It needs the compilation, so call session_load first." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private McpServerTool OverridesTool() => McpServerTool.Create(
        Overrides,
        new McpServerToolCreateOptions
        {
            Name = "overrides",
            Title = "What implements or overrides a declaration",
            Description =
                "Report what implements and what overrides one declaration by its documentation id, in both "
                + "directions: for a member, the members that implement it as an interface contract or override "
                + "it, and the one it implements or overrides itself; for a type, the types that derive from it "
                + "or implement it. Each entry names the relation and the file and span of the declaration. The "
                + "relations come from the symbol table of the compiler, so two overloads of one name are told "
                + "apart and a member that merely matches a name is not reported. It needs the compilation, so "
                + "call session_load first." + SessionHelp,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            UseStructuredContent = true
        });

    private static int Limit(int limit) => limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);

    private static CallToolResult Answer<T>(Func<T> answer)
    {
        try
        {
            var value = answer();
            var structured = JsonSerializer.SerializeToElement(value, Json);
            return new CallToolResult
            {
                StructuredContent = structured,
                Content = [new TextContentBlock { Text = structured.GetRawText() }],
                IsError = false
            };
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            // A question a session cannot answer is an answer with the reason in it: a caller learns what
            // to do next, and the session keeps serving the rest of the repository.
            var failure = JsonSerializer.SerializeToElement(new
            {
                tier = SessionTiers.Map,
                code = "request_failed",
                nextAction = "review_reason",
                reason = exception.Message
            }, Json);

            return new CallToolResult
            {
                StructuredContent = failure,
                Content = [new TextContentBlock { Text = failure.GetRawText() }],
                IsError = true
            };
        }
    }
}
