using System;

namespace AI.Assist.Mcp;

/// <summary>
/// One written form of a name: where it starts and how long it is. A rename needs exactly this and not
/// a span of a declaration, because the name inside a declaration is one token of it.
/// </summary>
public sealed class NameOccurrence
{
    /// <summary>The file relative to the root of the session, with forward slashes.</summary>
    public string File { get; init; } = string.Empty;

    /// <summary>The offset of the name in the file, as the session compiled it.</summary>
    public int Start { get; init; }

    public int Length { get; init; }

    /// <summary>True when this occurrence is the name written in a declaration rather than a use of it.</summary>
    public bool IsDeclaration { get; init; }
}
