using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Rename;

namespace AI.Assist.Mcp;

public sealed partial class ChangeQuery
{
    // Reuse the design-time inputs. Opening the solution through MSBuildWorkspace here
    // would run project code during a read-only preview.
    private async Task<string?> PreviewRenameAsync(
        IReadOnlyList<LoadedProject> projects, ChangePlan plan, SymbolInfo card, CancellationToken token)
    {
        using var workspace = new AdhocWorkspace();
        var solution = BuildSolution(workspace, projects, token);
        ISymbol? target = null;
        foreach (var project in solution.Projects)
        {
            var compilation = (await project.GetCompilationAsync(token).ConfigureAwait(false))!;
            if (plan.Id.StartsWith("local:", StringComparison.Ordinal))
            {
                if (project.Name != card.Project) continue;
                var tree = compilation.SyntaxTrees.FirstOrDefault(t => _services.Paths.Relative(_session.Root, t.FilePath) == card.File);
                if (tree == null) continue;
                var point = card.Span.Split('-')[0].Split(':');
                var offset = tree.GetText(token).Lines[int.Parse(point[0], System.Globalization.CultureInfo.InvariantCulture) - 1].Start
                    + int.Parse(point[1], System.Globalization.CultureInfo.InvariantCulture) - 1;
                var node = tree.GetRoot(token).FindToken(offset).Parent;
                if (node != null) target = compilation.GetSemanticModel(tree).GetDeclaredSymbol(node, token);
                if (target is not (ILocalSymbol or IParameterSymbol) || target.Name != card.Name)
                    return "The local declaration changed. Call symbol_at again.";
                break;
            }
            var symbol = DocumentationCommentId.GetFirstSymbolForDeclarationId(plan.Id, compilation);
            if (symbol == null || !SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)) continue;
            if (target != null) return "The declaration is ambiguous across loaded projects.";
            target = symbol;
        }
        if (target == null) return "No source declaration was found in the loaded projects.";

        var renamed = await Renamer.RenameSymbolAsync(solution, target, new SymbolRenameOptions(), plan.New, token)
            .ConfigureAwait(false);
        return await ValidateAsync(solution, renamed, plan, token).ConfigureAwait(false);
    }

    private Solution BuildSolution(AdhocWorkspace workspace, IReadOnlyList<LoadedProject> projects, CancellationToken token)
    {
        var solution = workspace.CurrentSolution;
        var ids = projects.ToDictionary(p => p.AssemblyName, p => ProjectId.CreateNewId(p.Project), StringComparer.OrdinalIgnoreCase);
        foreach (var project in projects)
        {
            var compilation = project.Compilation!;
            var id = ids[project.AssemblyName];
            solution = solution.AddProject(id, project.Project, project.AssemblyName, LanguageNames.CSharp)
                .WithProjectCompilationOptions(id, compilation.Options);
            if (compilation.SyntaxTrees.FirstOrDefault() is { } first)
                solution = solution.WithProjectParseOptions(id, first.Options);
            foreach (var tree in compilation.SyntaxTrees)
            {
                solution = solution.AddDocument(DocumentId.CreateNewId(id), Path.GetFileName(tree.FilePath),
                    tree.GetText(token), filePath: tree.FilePath);
            }
        }


        foreach (var project in projects)
        {
            var id = ids[project.AssemblyName];
            foreach (var reference in project.Compilation!.References)
            {
                if (reference is CompilationReference dependency &&
                    ids.TryGetValue(dependency.Compilation.AssemblyName!, out var other))
                    solution = solution.AddProjectReference(id, new ProjectReference(other));
                else
                    solution = solution.AddMetadataReference(id, reference);
            }
        }

        return solution;
    }

    private async Task<string?> ValidateAsync(Solution solution, Solution renamed, ChangePlan plan, CancellationToken token)
    {
        var seen = new HashSet<(string File, int Start)>();
        foreach (var project in renamed.Projects)
        {
            var original = solution.GetProject(project.Id)!;
            var before = (await original.GetCompilationAsync(token).ConfigureAwait(false))!;
            var after = (await project.GetCompilationAsync(token).ConfigureAwait(false))!;
            var baseline = before.GetDiagnostics(token).Where(d => d.Severity == DiagnosticSeverity.Error)
                .GroupBy(d => (d.Id, d.Location.SourceTree?.FilePath, d.GetMessage())).ToDictionary(g => g.Key, g => g.Count());
            foreach (var error in after.GetDiagnostics(token).Where(d => d.Severity == DiagnosticSeverity.Error))
            {
                var key = (error.Id, error.Location.SourceTree?.FilePath, error.GetMessage());
                if (!baseline.TryGetValue(key, out var count) || count == 0)
                    return "Change would introduce a compiler error in " + project.Name + ": " + error;
                baseline[key] = count - 1;
            }

            foreach (var id in project.GetChanges(original).GetChangedDocuments())
            {
                var old = original.GetDocument(id)!;
                var file = _services.Paths.Relative(_session.Root, old.FilePath!);
                var text = (await old.GetTextAsync(token).ConfigureAwait(false)).ToString();
                if (Read(file) != text) return "The source changed or is inaccessible: " + file;
                var edits = await project.GetDocument(id)!.GetTextChangesAsync(old, token).ConfigureAwait(false);
                foreach (var edit in edits)
                {
                    if (!seen.Add((file, edit.Span.Start))) continue;
                    plan.Edits.Add(new PlannedEdit
                    {
                        File = file, Start = edit.Span.Start, Length = edit.Span.Length,
                        Before = text.Substring(edit.Span.Start, edit.Span.Length),
                        After = edit.NewText ?? string.Empty,
                        Span = SpanOf(text, edit.Span.Start, edit.Span.Length)
                    });
                }
            }
        }
        return null;
    }
}
