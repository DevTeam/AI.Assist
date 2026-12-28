using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AI.Assist.Core;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace AI.Assist.Mcp;

/// <summary>
/// Builds a plan of a change and applies it later. A plan is a list of exact ranges, taken from the
/// syntax the session compiled, with the text those ranges held at that moment.
/// </summary>
/// <remarks>
/// Applying a plan is the only place in this server that writes a file of a repository. It checks two
/// things before it writes: the file is the one the plan was made from, byte for byte by length and
/// write time, and every range still holds the text the plan predicted. If either fails nothing is
/// written, because a half-applied plan leaves code that nobody previewed.
/// </remarks>
public sealed partial class ChangeQuery : IChangeQuery
{
    private readonly IServices _services;
    private readonly IWorkspaceSession _session;
    private readonly ISymbolQuery _symbols;
    private readonly IChangePlans _plans;

    public ChangeQuery(IServices services, IWorkspaceSession session, ISymbolQuery symbols, IChangePlans plans)
    {
        _services = services;
        _session = session;
        _symbols = symbols;
        _plans = plans;
    }

    public ChangePreview Rename(string id, string newName, CancellationToken cancellationToken = default)
    {
        var preview = new ChangePreview
        {
            Root = _session.Root,
            Kind = "rename",
            Id = id,
            New = newName
        };

        if (!IsIdentifier(preview.New))
        {
            preview.Reason = "A name has to be one C# identifier, so '" + preview.New + "' cannot be used. A preview "
                             + "writes nothing and no plan was made.";
            return Finish(preview, _session.LoadedProjects);
        }

        var projects = _session.LoadedProjects;
        if (projects.Count == 0)
        {
            preview.Tier = _session.MapFallback ? SessionTiers.Map : SessionTiers.Refused;
            preview.Reason = "No project of this session is loaded, so the names of " + preview.Id + " are unknown. "
                             + "A rename needs the bound code: call session_load first."
                             + (_session.MapFallback ? string.Empty : NoFallback);
            return Finish(preview, projects);
        }

        var card = _symbols.Get(preview.Id);
        if (card.Symbol == null)
        {
            preview.Tier = _session.MapFallback ? SessionTiers.Map : SessionTiers.Refused;
            preview.Reason = card.Reason.Length > 0
                ? card.Reason
                : "No declaration with the id " + preview.Id + " is held by this session.";
            return Finish(preview, projects);
        }

        preview.Old = card.Symbol.Name;
        if (string.Equals(preview.Old, preview.New, StringComparison.Ordinal))
        {
            preview.NoChanges = true;
            preview.Reason = "The declaration is already named " + preview.New + ", so the plan changes nothing.";
            return Finish(preview, projects);
        }

        if (projects.Any(project => project.IsStale()))
        {
            preview.Reason = "Project inputs changed. Call session_load before renaming.";
            return Finish(preview, projects);
        }

        var plan = new ChangePlan
        {
            PlanId = Guid.NewGuid().ToString("N"),
            Generation = _session.Generation,
            Id = preview.Id,
            Old = preview.Old,
            New = preview.New
        };

        var conflict = PreviewRenameAsync(projects, plan, card.Symbol, cancellationToken).GetAwaiter().GetResult();
        if (conflict != null)
        {
            preview.Reason = conflict;
            return Finish(preview, projects);
        }

        if (plan.Edits.Count == 0)
        {
            preview.NoChanges = true;
            preview.Reason = "Every name of " + preview.Id + " lies in a file this session cannot read, so the plan "
                             + "changes nothing.";
            return Finish(preview, projects);
        }

        plan.Stamps = Stamps(plan, PathOf);
        _plans.Add(plan);

        preview.PlanId = plan.PlanId;
        preview.Edits = plan.Edits.ToArray();
        preview.Files = Files(plan);
        preview.Reason = "A preview writes no file. Pass this planId to apply_change to write these edits. A rename of "
                         + "a public declaration also changes what other projects see: check impact before applying.";
        return Finish(preview, projects);
    }

    public ChangePreview Format(string file, CancellationToken cancellationToken = default)
    {
        var preview = new ChangePreview
        {
            Root = _session.Root,
            Kind = "format",
            Id = file
        };

        var text = Read(preview.Id);
        if (text == null)
        {
            preview.Reason = "No file '" + preview.Id + "' is readable under " + _session.Root + "; a preview never "
                             + "guesses at the file a caller meant.";
            return Finish(preview, _session.LoadedProjects);
        }

        var normalized = Normalize(text);
        if (string.Equals(normalized, text, StringComparison.Ordinal))
        {
            preview.NoChanges = true;
            preview.Files = new[] { preview.Id };
            preview.Reason = "The file already has the whitespace this session writes, so the plan changes nothing.";
            return Finish(preview, _session.LoadedProjects);
        }

        // One edit that replaces the whole file, because the whitespace rules of this tool are about the
        // file and not about one line: a line-by-line plan would describe more than it changes.
        var edit = new PlannedEdit
        {
            File = preview.Id,
            Start = 0,
            Length = text.Length,
            Before = text,
            After = normalized,
            Span = SpanOf(text, 0, text.Length)
        };

        var plan = new ChangePlan
        {
            PlanId = Guid.NewGuid().ToString("N"),
            Id = preview.Id
        };

        plan.Edits.Add(edit);
        plan.Stamps = Stamps(plan, PathOf);
        _plans.Add(plan);

        preview.PlanId = plan.PlanId;
        preview.Edits = new[] { edit };
        preview.Files = new[] { preview.Id };
        preview.Reason = "A preview writes no file. The edit replaces the whole file with the whitespace this session "
                         + "writes: no byte order mark, the line breaks the file already uses, no whitespace at the end "
                         + "of a line, and a final line break. Pass this planId to apply_change to write it.";
        return Finish(preview, _session.LoadedProjects);
    }

    public ChangePreview AddUsing(string file, string @namespace, CancellationToken cancellationToken = default)
    {
        var preview = new ChangePreview
        {
            Root = _session.Root,
            Kind = "using",
            Id = file,
            New = @namespace
        };

        var text = Read(preview.Id);
        if (text == null)
        {
            preview.Reason = "No file '" + preview.Id + "' is readable under " + _session.Root + "; a preview never "
                             + "guesses at the file a caller meant.";
            return Finish(preview, _session.LoadedProjects);
        }

        if (!IsNamespace(preview.New))
        {
            preview.Reason = "'" + preview.New + "' is not a namespace name, so no using directive was planned. "
                             + "A name is a sequence of identifiers separated by dots.";
            return Finish(preview, _session.LoadedProjects);
        }

        var unit = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        if (unit.Members.Count == 1 && unit.Members[0] is Microsoft.CodeAnalysis.CSharp.Syntax.BaseNamespaceDeclarationSyntax scope
            && scope.Name.ToString() == preview.New)
        {
            preview.NoChanges = true;
            preview.Reason = "The file already declares this namespace.";
            return Finish(preview, _session.LoadedProjects);
        }
        foreach (var directive in unit.Usings)
        {
            if (string.Equals(directive.NamespaceOrType.ToString(), preview.New, StringComparison.Ordinal))
            {
                preview.NoChanges = true;
                preview.Files = new[] { preview.Id };
                preview.Reason = "The file already imports " + preview.New + ", so the plan changes nothing.";
                return Finish(preview, _session.LoadedProjects);
            }
        }

        // The directive goes after the last one the file already has, or before its first member: both
        // places keep the file as it was and insert one line. The edit is a zero-length range, so the
        // answer of a preview carries one line and not the text of the whole file.
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var directiveText = "using " + preview.New + ";";
        int offset;
        string insert;
        if (unit.Usings.Count > 0)
        {
            offset = unit.Usings[unit.Usings.Count - 1].Span.End;
            insert = newline + directiveText;
        }
        else if (unit.Members.Count > 0)
        {
            offset = unit.Members[0].SpanStart;
            insert = directiveText + newline + newline;
        }
        else
        {
            offset = text.Length;
            insert = (text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal) ? newline : string.Empty)
                     + directiveText + newline;
        }

        foreach (var project in _session.LoadedProjects)
        {
            var compilation = project.Compilation!;
            var tree = compilation.SyntaxTrees.FirstOrDefault(t => _services.Paths.Canonicalize(t.FilePath) == PathOf(file));
            if (tree == null) continue;
            if (project.IsStale() || tree.GetText(cancellationToken).ToString() != text)
            {
                preview.Reason = "Project inputs changed. Call session_load before importing a namespace.";
                return Finish(preview, _session.LoadedProjects);
            }
            var candidate = tree.WithChangedText(tree.GetText(cancellationToken).WithChanges(
                new TextChange(new TextSpan(offset, 0), insert)));
            var before = compilation.GetSemanticModel(tree).GetDiagnostics(cancellationToken: cancellationToken)
                .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
                .Select(d => (d.Id, d.GetMessage())).ToList();
            var after = compilation.ReplaceSyntaxTree(tree, candidate).GetSemanticModel(candidate);
            foreach (var error in after.GetDiagnostics(cancellationToken: cancellationToken))
            {
                if (error.Severity != Microsoft.CodeAnalysis.DiagnosticSeverity.Error || before.Remove((error.Id, error.GetMessage()))) continue;
                preview.Reason = "Import would introduce a compiler error: " + error;
                return Finish(preview, _session.LoadedProjects);
            }
        }

        var edit = new PlannedEdit
        {
            File = preview.Id,
            Start = offset,
            Length = 0,
            Before = string.Empty,
            After = insert,
            Span = SpanOf(text, offset, 0)
        };

        var plan = new ChangePlan
        {
            PlanId = Guid.NewGuid().ToString("N"),
            Id = preview.Id,
            New = preview.New
        };

        plan.Edits.Add(edit);
        plan.Stamps = Stamps(plan, PathOf);
        _plans.Add(plan);

        preview.PlanId = plan.PlanId;
        preview.Edits = new[] { edit };
        preview.Files = new[] { preview.Id };
        preview.Reason = "A preview writes no file. The edit inserts one using directive and touches nothing else. "
                         + "Check with usings that the namespace really makes the name bind before applying it.";
        return Finish(preview, _session.LoadedProjects);
    }

    public ChangeApplied Validate(string planId) => Inspect(planId, false, default);

    public ChangeApplied Apply(string planId, CancellationToken cancellationToken = default)
    {
        lock (_plans) return Inspect(planId, true, cancellationToken);
    }

    private ChangeApplied Inspect(string planId, bool write, CancellationToken cancellationToken)
    {
        var applied = new ChangeApplied
        {
            Root = _session.Root,
            PlanId = planId
        };

        var plan = _plans.Find(applied.PlanId);
        if (plan == null)
        {
            applied.NextAction = "preview_again";
            applied.Code = _plans.Used(planId) ? "plan_applied" : _plans.Evicted(planId) ? "plan_evicted" : "plan_unknown";
            if (applied.Code == "plan_applied") applied.NextAction = "check_results";
            applied.Reason = applied.Code switch
            {
                "plan_applied" => "No plan remains. This plan was already applied.",
                "plan_evicted" => "The plan was evicted after newer previews. Preview again.",
                _ => "No plan with this id is held by this session. Preview the change first."
            };
            return Finish(applied, _session.LoadedProjects);
        }

        applied.Code = "plan_stale";
        applied.NextAction = "preview_again";
        // Every file is read and checked before any of them is written.
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        var edits = new Dictionary<string, List<PlannedEdit>>(StringComparer.Ordinal);
        foreach (var edit in plan.Edits)
        {
            if (!contents.ContainsKey(edit.File))
            {
                var text = Read(edit.File);
                if (text == null)
                {
                    applied.Reason = "The file '" + edit.File + "' of the plan is not readable any more, so nothing "
                                     + "was written.";
                    return Finish(applied, _session.LoadedProjects);
                }

                var current = FileStamp.Of(PathOf(edit.File));
                if (current == null
                    || !plan.Stamps.TryGetValue(edit.File, out var expected)
                    || !current.Value.Equals(expected))
                {
                    applied.Reason = "The file '" + edit.File + "' changed after the plan was made, so the ranges in "
                                     + "the plan no longer describe it and nothing was written. Make the plan again.";
                    return Finish(applied, _session.LoadedProjects);
                }

                contents[edit.File] = text;
                edits[edit.File] = new List<PlannedEdit>();
            }

            var body = contents[edit.File];
            if (edit.Start < 0
                || edit.Start + edit.Length > body.Length
                || !string.Equals(body.Substring(edit.Start, edit.Length), edit.Before, StringComparison.Ordinal))
            {
                applied.Reason = "The text at " + edit.Span + " of '" + edit.File + "' is not what the plan previewed, "
                                 + "so nothing was written. Make the plan again.";
                return Finish(applied, _session.LoadedProjects);
            }

            edits[edit.File].Add(edit);
        }

        if (plan.Generation is { } generation && (generation != _session.Generation || _session.LoadedProjects.Any(p => p.IsStale())))
        {
            applied.Reason = "The compilation changed after the plan was made. Preview again.";
            return Finish(applied, _session.LoadedProjects);
        }

        applied.Code = applied.NextAction = string.Empty;
        applied.Valid = true;
        if (!write)
        {
            applied.Files = edits.Count;
            applied.Edits = plan.Edits.Count;
            applied.Reason = "The plan still matches the session and its files. No changes were written.";
            return Finish(applied, _session.LoadedProjects);
        }

        cancellationToken.ThrowIfCancellationRequested();
        foreach (var pair in edits)
        {
            var builder = new StringBuilder(contents[pair.Key]);

            // From the end of a file to its beginning, so an edit never moves an offset of a later one.
            pair.Value.Sort((left, right) => right.Start.CompareTo(left.Start));
            foreach (var edit in pair.Value)
            {
                builder.Remove(edit.Start, edit.Length);
                builder.Insert(edit.Start, edit.After);
            }

            Write(pair.Key, builder.ToString());
            applied.Files++;
            applied.Edits += pair.Value.Count;
        }

        _plans.Remove(plan.PlanId);
        applied.Applied = true;

        // The compilations this session holds describe the text as it was, and a caller that has just
        // written is the one caller that should not have to remember a separate call: the projects that
        // hold a written file, and the projects that depend on them, are compiled again here.
        int reloaded;
        try
        {
            reloaded = _session.Refresh(Files(plan), cancellationToken)
                .Projects.Count(item => item.Loaded);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            // A reload that fails is not a write that failed: the code is on disk, and the answer says
            // what the session could not do about it instead of reporting a half-applied change.
            applied.Code = "refresh_required";
            applied.NextAction = "session_load";
            applied.Stale = true;
            applied.Reason = "Every edit of the plan is on disk, but the projects that hold it could not be "
                             + "compiled again: " + exception.Message + " Call session_load before asking about "
                             + "this code.";
            return Finish(applied, _session.LoadedProjects);
        }

        // The undo is a plan like any other, so it is applied by the same call and checks the same thing:
        // the file has not moved on since this write, and every range still holds what this write left.
        var undo = UndoOf(plan, contents);
        if (undo != null)
        {
            _plans.Add(undo);
            applied.UndoPlanId = undo.PlanId;
            applied.UndoEdits = undo.Edits.Count;
        }

        applied.Reason = "Every edit of the plan is on disk."
                         + (reloaded > 0
                             ? " The session compiled " + reloaded.ToString(CultureInfo.InvariantCulture)
                               + " project(s) again from the new text, so its answers describe the code as it is now."
                             : " No project this session holds compiles the file, so call session_load before asking"
                               + " about this code.")
                         + (undo == null
                             ? string.Empty
                             : " To put the code back as it was, pass " + undo.PlanId + " to apply_change.");
        return Finish(applied, _session.LoadedProjects);
    }

    /// <summary>
    /// The plan that reverses one that was just applied: each edit replaces the text the write left with
    /// the text that was there before it. A file whose text was rewritten as a whole — a format — is put
    /// back as a whole, and a rename puts every name back where it stood.
    /// </summary>
    /// <remarks>
    /// The undo describes a fixed text and not "whatever is there now": a person who edited the file after
    /// the write makes the undo refuse instead of erasing their work, which is the same rule the write
    /// follows.
    /// </remarks>
    private ChangePlan? UndoOf(ChangePlan plan, Dictionary<string, string> before)
    {
        var undo = new ChangePlan
        {
            PlanId = Guid.NewGuid().ToString("N"),
            Id = plan.Id,
            Old = plan.New,
            New = plan.Old
        };

        var after = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var edit in plan.Edits)
        {
            if (!after.TryGetValue(edit.File, out var text))
            {
                text = Read(edit.File);
                if (text == null)
                {
                    return null;
                }

                after[edit.File] = text;
            }
        }

        // One edit per file and not one per name: the write already replaced whole files, so the undo
        // describes the same unit and cannot disagree with itself about an offset.
        foreach (var pair in after)
        {
            if (!before.TryGetValue(pair.Key, out var original))
            {
                return null;
            }

            undo.Edits.Add(new PlannedEdit
            {
                File = pair.Key,
                Start = 0,
                Length = pair.Value.Length,
                Before = pair.Value,
                After = original,
                Span = SpanOf(pair.Value, 0, pair.Value.Length)
            });
        }

        undo.Stamps = Stamps(undo, PathOf);
        return undo.Edits.Count == 0 ? null : undo;
    }

    /// <summary>An answer that applies nothing, stamped like every other answer of the session.</summary>
    public ChangeApplied Refused(string planId, string reason) =>
        Finish(
            new ChangeApplied
            {
                Root = _session.Root,
                Code = "write_denied", NextAction = "check_permissions",
                PlanId = planId,
                Reason = reason
            },
            _session.LoadedProjects);

    /// <summary>The sentence a refusal adds when the server was started without a fallback to the map.</summary>
    private const string NoFallback =
        " This server was started with --no-map-fallback, so it refuses instead of describing the map of "
        + "the last build.";

    /// <summary>The provenance of an answer of a change, in one place.</summary>
    private T Finish<T>(T answer, IReadOnlyList<LoadedProject> projects)
        where T : IAnswered
    {
        answer.Generation = _session.Generation;
        if (answer is ChangePreview { PlanId.Length: 0, NoChanges: false } preview)
        {
            preview.Code = projects.Count == 0 ? "compilation_not_loaded" : "preview_refused";
            preview.NextAction = projects.Count == 0 ? "session_load" : "review_reason";
        }
        foreach (var project in projects)
        {
            if (project.IsStale())
            {
                answer.Stale = true;
                if (answer is ChangeApplied { Applied: true } written)
                {
                    written.Code = "refresh_required";
                    written.NextAction = "session_load";
                }
                break;
            }
        }

        return answer;
    }

    /// <summary>The state of every file a plan touches, so applying it can refuse a file that moved on.</summary>
    private static Dictionary<string, FileStamp> Stamps(ChangePlan plan, Func<string, string> pathOf)
    {
        var stamps = new Dictionary<string, FileStamp>(StringComparer.Ordinal);
        foreach (var edit in plan.Edits)
        {
            if (stamps.ContainsKey(edit.File))
            {
                continue;
            }

            var path = pathOf(edit.File);
            var stamp = FileStamp.Of(path);
            if (stamp != null)
            {
                stamps[edit.File] = stamp.Value;
            }
        }

        return stamps;
    }

    private static string[] Files(ChangePlan plan)
    {
        var files = new List<string>();
        foreach (var edit in plan.Edits)
        {
            if (!files.Contains(edit.File))
            {
                files.Add(edit.File);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files.ToArray();
    }

    /// <summary>The text of a file of the session, or <c>null</c> when it cannot be read.</summary>
    private string? Read(string file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return null;
        }

        var path = PathOf(file);
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void Write(string file, string text) => File.WriteAllText(PathOf(file), text);

    /// <summary>
    /// The absolute path of a file of the session. A relative path is resolved under the root and refused
    /// when it leaves it, so a tool that writes cannot be pointed at a file outside the repository.
    /// </summary>
    /// <remarks>
    /// Both sides of the comparison are canonicalized: the root of a session is held in the canonical
    /// form of this tool and a path built by the runtime uses the separator of the platform, and
    /// comparing the two spellings directly would refuse every file of the session.
    /// </remarks>
    private string PathOf(string file)
    {
        var root = _services.Paths.Canonicalize(_session.Root);
        var combined = _services.Paths.Canonicalize(
            Path.GetFullPath(Path.Combine(_session.Root, file.Replace('/', Path.DirectorySeparatorChar))));

        if (!string.Equals(combined, root, StringComparison.OrdinalIgnoreCase)
            && !combined.StartsWith(root.EndsWith("/", StringComparison.Ordinal) ? root : root + "/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The path '" + file + "' leaves the root of this session.");
        }

        return combined;
    }

    /// <summary>1-based <c>line:column-line:column</c> of a range of a text.</summary>
    private static string SpanOf(string text, int start, int length)
    {
        var first = PositionOf(text, start);
        var last = PositionOf(text, start + length);
        return (first.Line + 1).ToString(CultureInfo.InvariantCulture)
               + ":" + (first.Character + 1).ToString(CultureInfo.InvariantCulture)
               + "-" + (last.Line + 1).ToString(CultureInfo.InvariantCulture)
               + ":" + (last.Character + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static LinePosition PositionOf(string text, int offset) =>
        SourceText.From(text).Lines.GetLinePosition(Math.Min(Math.Max(offset, 0), text.Length));

    /// <summary>
    /// The text of a file with the whitespace this tool writes: no byte order mark, the line breaks the
    /// file already uses, no whitespace at the end of a line, and a final line break. Nothing else is
    /// touched, because the formatter of this tool has no opinion about the shape of code.
    /// </summary>
    private static string Normalize(string text)
    {
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var body = text.TrimStart('\uFEFF');
        var lines = body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = lines[i].TrimEnd(' ', '\t');
        }

        // The split of a text that ends with a line break leaves an empty last element: dropping it and
        // adding the break back is what makes the result end with exactly one.
        var last = lines.Length - 1;
        while (last >= 0 && lines[last].Length == 0)
        {
            last--;
        }

        var builder = new StringBuilder();
        for (var i = 0; i <= last; i++)
        {
            builder.Append(lines[i]);
            if (i < last)
            {
                builder.Append(newline);
            }
        }

        if (last >= 0)
        {
            builder.Append(newline);
        }

        return builder.ToString();
    }

    /// <summary>True when a name is a sequence of C# identifiers separated by dots.</summary>
    private static bool IsNamespace(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        foreach (var part in name.Split('.'))
        {
            if (!IsIdentifier(part))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>True when a text is one C# identifier: a rename that produced anything else is not a rename.</summary>
    private static bool IsIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name) || !SyntaxFacts.IsIdentifierStartCharacter(name[0]))
        {
            return false;
        }

        for (var i = 1; i < name.Length; i++)
        {
            if (!SyntaxFacts.IsIdentifierPartCharacter(name[i]))
            {
                return false;
            }
        }

        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
               && SyntaxFacts.GetContextualKeywordKind(name) == SyntaxKind.None;
    }
}
