using System;
using System.Threading;

namespace AI.Assist.Mcp;

/// <summary>What a preview of a change would do, and the identifier that applies it.</summary>
public sealed class ChangePreview : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Code { get; set; } = string.Empty;
    public string NextAction { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    /// <summary>The plan to pass to <c>apply_change</c>, or an empty string when there is nothing to change.</summary>
    public string PlanId { get; set; } = string.Empty;

    /// <summary><c>rename</c>, <c>format</c> or <c>undo</c>.</summary>
    public string Kind { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public string Old { get; set; } = string.Empty;

    public string New { get; set; } = string.Empty;

    public PlannedEdit[] Edits { get; set; } = Array.Empty<PlannedEdit>();

    /// <summary>The number of edits, which is what a reader checks before applying.</summary>
    public int Count => Edits.Length;

    /// <summary>The files the change touches.</summary>
    public string[] Files { get; set; } = Array.Empty<string>();

    /// <summary>True when the plan changes nothing, which is not an error and is worth saying.</summary>
    public bool NoChanges { get; set; }
}

/// <summary>What applying a plan did.</summary>
public sealed class ChangeApplied : IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Code { get; set; } = string.Empty;
    public string NextAction { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    public int Generation { get; set; }

    public bool Stale { get; set; }

    public string PlanId { get; set; } = string.Empty;

    /// <summary>True once every edit of the plan is on disk.</summary>
    public bool Valid { get; set; }

    public bool Applied { get; set; }

    public int Files { get; set; }

    public int Edits { get; set; }

    /// <summary>
    /// The plan that puts every file back the way it was before this one was applied, or an empty string
    /// when nothing was written. It is an ordinary plan, so it is applied by <c>apply_change</c> and
    /// carries the same checks: a file that changed after the write is refused instead of overwritten, and
    /// a plan is used once. A caller that wrote something it no longer wants does not edit by hand.
    /// </summary>
    public string UndoPlanId { get; set; } = string.Empty;

    /// <summary>How many edits of the plan are on disk, which is what made an undo necessary.</summary>
    public int UndoEdits { get; set; }
}

/// <summary>
/// The changes a session can make to the code it holds: a preview that writes nothing, an apply that
/// writes exactly what was previewed, and a format that normalizes the whitespace of a file.
/// </summary>
public interface IChangeQuery
{
    /// <summary>A rename of one declaration with an exact list of the names it replaces.</summary>
    ChangePreview Refactor(string kind, string file, string argument, string selector, int start, int end, CancellationToken token);

    ChangePreview Rename(string id, string newName, CancellationToken cancellationToken = default);

    /// <summary>A normalization of the whitespace of one file.</summary>
    ChangePreview Format(string file, CancellationToken cancellationToken = default);

    /// <summary>
    /// A plan that adds one using directive to a file. A namespace the file already imports is reported
    /// as no change rather than added twice, and the plan is an ordinary one: it is applied by the same
    /// call and checked the same way.
    /// </summary>
    ChangePreview AddUsing(string file, string @namespace, CancellationToken cancellationToken = default);

    /// <summary>Applies a plan by its identifier, verifying the text it replaces.</summary>
    ChangeApplied Validate(string planId);

    ChangeApplied Apply(string planId, CancellationToken cancellationToken = default);

    /// <summary>
    /// An answer that applies nothing, with the reason and the provenance of every other answer. A tool
    /// that refuses a write before the plan is even read still describes the session: an answer with an
    /// empty root and generation zero would be the one answer of this server that cannot be told apart
    /// from another session's.
    /// </summary>
    ChangeApplied Refused(string planId, string reason);
}
