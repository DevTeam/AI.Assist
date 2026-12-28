using System;

namespace AI.Assist.Mcp;

/// <summary>One problem the compiler reported about the code a session holds.</summary>
public sealed class DiagnosticItem
{
    /// <summary>The identifier of the rule, such as <c>CS0103</c>.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>error, warning, info or hidden.</summary>
    public string Severity { get; set; } = string.Empty;

    /// <summary>The message, in the invariant culture and without a trailing period of its own.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>The file relative to the root of the session, or an empty string when it names none.</summary>
    public string File { get; set; } = string.Empty;

    /// <summary>1-based <c>line:column-line:column</c>, or an empty string when it names no place.</summary>
    public string Span { get; set; } = string.Empty;

    /// <summary>The project the file belongs to.</summary>
    public string Project { get; set; } = string.Empty;

    /// <summary>The text of the line the problem is on, trimmed, so a reader sees it without opening the file.</summary>
    public string Text { get; set; } = string.Empty;
}

/// <summary>The problems of the code a session holds.</summary>
public sealed class DiagnosticsResult : IPagedResult, IAnswered
{
    public string Root { get; set; } = string.Empty;

    public string Tier { get; set; } = SessionTiers.Compilation;

    public string Code { get; set; } = string.Empty;
    public string NextAction { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    /// <summary>The projects the answer covers.</summary>
    public string[] Projects { get; set; } = Array.Empty<string>();

    public DiagnosticItem[] Diagnostics { get; set; } = Array.Empty<DiagnosticItem>();

    /// <summary>The number of problems found, which may exceed the ones the answer holds.</summary>
    public int Count { get; set; }

    /// <summary>How many of them are errors, over the whole set and not only over this page.</summary>
    public int Errors { get; set; }

    public System.Collections.Generic.Dictionary<string, int> CountsById { get; set; } = new();

        public bool Truncated { get; set; }

    /// <summary>What cut the answer: the limit of records or the budget of characters.</summary>
    public string CutBy { get; set; } = string.Empty;

    public string? NextCursor { get; set; }

    public int Generation { get; set; }

    public bool Stale { get; set; }
}
