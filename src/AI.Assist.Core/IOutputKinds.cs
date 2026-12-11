namespace AI.Assist.Core;

/// <summary>What kind of assembly a project produces. It decides how the compiler reads top-level statements.</summary>
public interface IOutputKinds
{
    /// <summary>The Roslyn output kind of an MSBuild <c>OutputType</c>: library, exe, winexe or module.</summary>
    Microsoft.CodeAnalysis.OutputKind Parse(string? outputType);
}
