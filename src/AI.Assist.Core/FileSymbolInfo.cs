namespace AI.Assist.Core;

/// <summary>What a card needs to know about one declaration of a file, without the Roslyn symbol.</summary>
public sealed class FileSymbolInfo
{
    public FileSymbolInfo(string file, string documentation, bool isType, bool isExported)
    {
        File = file;
        Documentation = documentation;
        IsType = isType;
        IsExported = isExported;
    }

    public string File { get; }

    public string Documentation { get; }

    public bool IsType { get; }

    public bool IsExported { get; }
}
