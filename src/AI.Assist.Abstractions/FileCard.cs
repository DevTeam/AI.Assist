namespace AI.Assist.Abstractions;

/// <summary>One file of a project: where it is, what it is for and what it contains.</summary>
public sealed class FileCard
{
    public string Path { get; set; } = string.Empty;

    /// <summary>src, test, docs or other.</summary>
    public string Role { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    /// <summary>
    /// The target framework the card belongs to. One file compiled for two frameworks has one card
    /// per framework, because what it contains differs between them.
    /// </summary>
    public string Framework { get; set; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;

    public long Bytes { get; set; }

    public int Lines { get; set; }

    public string Language { get; set; } = "csharp";

    public int PublicSymbols { get; set; }

    public string Summary { get; set; } = string.Empty;

    /// <summary>First meaningful line, so a reader recognises the shape of the file without opening it.</summary>
    public string Head { get; set; } = string.Empty;
}
