using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
    ResolveResult Resolve(string file, int line, int column);

    /// <summary>
    /// The problems of one file, over <paramref name="text"/> when a caller supplies it and over the
    /// file on disk otherwise. It writes nothing: the text is parsed and substituted into the
    /// compilation the session holds.
    /// </summary>
    CheckResult Check(string file, string? text);
}

/// <summary>The semantic questions of one session, asked of the compilations it holds.</summary>
public sealed class RoslynQuery : IRoslynQuery
{
    private readonly IServices _services;
    private readonly IWorkspaceSession _session;
    private readonly ISymbolQuery _symbols;

    public RoslynQuery(IServices services, IWorkspaceSession session, ISymbolQuery symbols)
    {
        _services = services;
        _session = session;
        _symbols = symbols;
    }

    public ResolveResult Resolve(string file, int line, int column)
    {
        var result = new ResolveResult
        {
            Root = _session.Root,
            File = file ?? string.Empty,
            Tier = SessionTiers.Compilation
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain<ResolveResult>(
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
            return Explain<ResolveResult>(
                result,
                "No loaded project compiles a file named '" + result.File + "', or the position lies past its "
                + "last line. The answer names no binding rather than guessing one from a similar place.",
                projects);
        }

        var text = model.SyntaxTree.GetText();
        result.File = _services.Paths.Relative(project.Request?.BaseDirectory ?? _session.Root, model.SyntaxTree.FilePath);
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
                result.Alias = alias.Target?.ToDisplayString() ?? string.Empty;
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

    public CheckResult Check(string file, string? text)
    {
        var result = new CheckResult
        {
            Root = _session.Root,
            File = file ?? string.Empty,
            Tier = SessionTiers.Compilation,
            Checked = text == null ? "file" : "text"
        };

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            return Explain<CheckResult>(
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
                foreach (var diagnostic in model.GetDiagnostics(cancellationToken: CancellationToken.None))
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
                result.Reason = text == null
                    ? "The answer describes the file as it is on disk. Only the compiler runs: an analyzer or a "
                      + "source generator of the project adds no diagnostic here."
                    : "The answer describes the text the caller sent, substituted into the compilation this "
                      + "session holds; no file was written. Only the compiler runs, so an analyzer adds nothing.";
                return Mark(projects, result);
            }
        }

        return Explain<CheckResult>(
            result,
            "No loaded project compiles a file named '" + result.File + "'. A check needs the compilation that "
            + "file belongs to: load its project, or name the path as the session spells it.",
            projects);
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

    /// <summary>An answer that carries a reason and no record, stamped like every other answer.</summary>
    private T Explain<T>(T answer, string reason, IReadOnlyList<LoadedProject> projects)
        where T : IAnswered
    {
        answer.Tier = SessionTiers.Map;
        answer.Reason = reason;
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
