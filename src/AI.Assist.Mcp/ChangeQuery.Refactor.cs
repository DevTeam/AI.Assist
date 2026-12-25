using System;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AI.Assist.Mcp;

public sealed partial class ChangeQuery
{
    public ChangePreview Refactor(string kind, string file, string argument, string selector, int start, int end, CancellationToken token)
    {
        var projects = _session.LoadedProjects;
        var preview = new ChangePreview { Root = _session.Root, Kind = kind, Id = file };
        if (projects.Count == 0 || projects.Any(p => p.IsStale()))
        {
            preview.Reason = "Call session_load before planning a change.";
            return Finish(preview, projects);
        }

        using var workspace = new AdhocWorkspace();
        var solution = BuildSolution(workspace, projects, token);
        var plan = new ChangePlan { PlanId = Guid.NewGuid().ToString("N"), Id = file, Generation = _session.Generation };
        var document = DocumentFor(solution, file);
        var unit = (CompilationUnitSyntax)document.GetSyntaxRootAsync(token).GetAwaiter().GetResult()!;
        var model = document.GetSemanticModelAsync(token).GetAwaiter().GetResult()!;
        var changed = solution;
        switch (kind)
        {
            case "organize_usings":
            {
                if (unit.Usings.Any(u => u.ContainsDirectives || u.GetLeadingTrivia().Any(t => !t.IsKind(SyntaxKind.WhitespaceTrivia)
                    && !t.IsKind(SyntaxKind.EndOfLineTrivia))))
                    throw new ArgumentException("Handle comments and conditional imports manually.");
                var unused = model.GetDiagnostics(cancellationToken: token).Where(d => d.Id == "CS8019")
                    .Select(d => d.Location.SourceSpan).ToArray();
                var imports = unit.Usings.Where(u => !unused.Any(span => span.Contains(u.Span)))
                    .OrderByDescending(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                    .ThenBy(u => u.NamespaceOrType.ToString(), StringComparer.Ordinal);
                unit = unit.WithUsings(SyntaxFactory.List(imports));
                break;
            }
            case "change_signature":
            {
                var declaration = unit.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .SingleOrDefault(m => model.GetDeclaredSymbol(m, token)?.GetDocumentationCommentId() == selector)
                    ?? throw new ArgumentException("Method not found in the selected file.");
                var parameters = SyntaxFactory.ParseParameterList("(" + argument + ")");
                if (parameters.ContainsDiagnostics || parameters.Parameters.Count != 1 || parameters.Parameters[0].Default == null
                    || parameters.ToFullString() != "(" + argument + ")")
                    throw new ArgumentException("Supply one optional parameter with a default value.");
                unit = unit.ReplaceNode(declaration, declaration.WithParameterList(
                    declaration.ParameterList.AddParameters(parameters.Parameters[0].WithLeadingTrivia(SyntaxFactory.Space))));
                break;
            }
            case "extract_method":
            {
                if (!IsIdentifier(argument) || start <= 0 || end < start) throw new ArgumentException("Invalid function name or range.");
                var statements = unit.DescendantNodes().OfType<StatementSyntax>()
                    .Where(s => s.Parent is BlockSyntax && s.GetLocation().GetLineSpan().StartLinePosition.Line + 1 >= start
                        && s.GetLocation().GetLineSpan().EndLinePosition.Line + 1 <= end)
                    .Where(s => !s.Ancestors().OfType<StatementSyntax>().Any(a => a.Parent is BlockSyntax
                        && a.GetLocation().GetLineSpan().StartLinePosition.Line + 1 >= start
                        && a.GetLocation().GetLineSpan().EndLinePosition.Line + 1 <= end)).ToArray();
                if (statements.Length == 0 || statements[0].Parent is not BlockSyntax block
                    || statements.Any(s => s.Parent != block || s.ContainsDirectives ||
                        s.DescendantNodesAndSelf().Any(n => n is ReturnStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax
                            or GotoStatementSyntax or YieldStatementSyntax or AwaitExpressionSyntax or LocalFunctionStatementSyntax)))
                    throw new ArgumentException("Select contiguous statements without control transfers in one block.");
                var call = SyntaxFactory.ParseStatement(argument + "();").WithLeadingTrivia(statements[0].GetLeadingTrivia());
                var function = SyntaxFactory.LocalFunctionStatement(SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.VoidKeyword)), argument)
                    .WithParameterList(SyntaxFactory.ParameterList()).WithBody(SyntaxFactory.Block(statements))
                    .NormalizeWhitespace().WithLeadingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed)
                    .WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed);
                var first = block.Statements.IndexOf(statements[0]);
                var replacement = block.Statements.Take(first).Append(call).Append(function).Concat(block.Statements.Skip(first + statements.Length));
                unit = unit.ReplaceNode(block, block.WithStatements(SyntaxFactory.List(replacement)));
                break;
            }
            case "move_type":
            {
                var other = DocumentFor(solution, argument);
                if (other.Id == document.Id || other.Project.Id != document.Project.Id)
                    throw new ArgumentException("Choose another existing file in this project.");
                var destination = (CompilationUnitSyntax)other.GetSyntaxRootAsync(token).GetAwaiter().GetResult()!;
                var type = unit.DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
                    .SingleOrDefault(t => t.Identifier.ValueText == selector && t.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                    ?? throw new ArgumentException("Top-level type not found.");
                if (type.ContainsDirectives || type.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Count() > 1)
                    throw new ArgumentException("Nested namespaces and conditional declarations are unsupported.");
                if (type.Parent is BaseNamespaceDeclarationSyntax scope)
                {
                    var to = destination.Members.OfType<BaseNamespaceDeclarationSyntax>().SingleOrDefault(n => n.Name.ToString() == scope.Name.ToString())
                        ?? throw new ArgumentException("Destination namespace does not match.");
                    destination = destination.ReplaceNode(to, to.AddMembers(type));
                }
                else if (destination.Members.Any(m => m is FileScopedNamespaceDeclarationSyntax))
                    throw new ArgumentException("Destination has a file-scoped namespace.");
                else destination = destination.AddMembers(type);
                unit = unit.RemoveNode(type, SyntaxRemoveOptions.KeepNoTrivia)!;
                changed = changed.WithDocumentSyntaxRoot(other.Id, destination);
                break;
            }
            default: throw new ArgumentException("Unknown refactoring.");
        }

        changed = changed.WithDocumentSyntaxRoot(document.Id, unit);
        var conflict = ValidateAsync(solution, changed, plan, token).GetAwaiter().GetResult();
        if (conflict != null || plan.Edits.Count == 0)
        {
            preview.NoChanges = true;
            preview.Reason = conflict ?? "No edits required.";
            return Finish(preview, projects);
        }
        plan.Stamps = Stamps(plan, PathOf);
        _plans.Add(plan);
        preview.PlanId = plan.PlanId;
        preview.Edits = plan.Edits.ToArray();
        preview.Files = Files(plan);
        preview.Reason = "Review these changes before calling apply_change. No files have been written.";
        return Finish(preview, projects);
    }

    private Document DocumentFor(Solution solution, string file)
    {
        var path = PathOf(file);
        return solution.Projects.SelectMany(p => p.Documents)
            .SingleOrDefault(d => d.FilePath != null && _services.Paths.Canonicalize(d.FilePath) == path)
            ?? throw new ArgumentException("File not found in a loaded project: " + file);
    }
}
