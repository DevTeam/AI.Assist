using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Core;

/// <summary>Turns a configured language version name into the Roslyn enum value.</summary>
public interface ILanguageVersionParser
{
    LanguageVersion Parse(string? value);
}
