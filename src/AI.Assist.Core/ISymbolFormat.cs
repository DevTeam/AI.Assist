using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>The single display shape of a signature: qualified, with modifiers, types and parameters.</summary>
public interface ISymbolFormat
{
    SymbolDisplayFormat Signature { get; }

    string KindOf(ISymbol symbol);

    /// <summary>
    /// A signature on one line: the display text with every run of whitespace collapsed to a single
    /// space. A map line that wrapped would break a reader that treats one record as one line.
    /// </summary>
    string Compact(ISymbol symbol);

    /// <summary>public, internal, protected, protected internal, private protected or private.</summary>
    string AccessibilityOf(Accessibility accessibility);

    string NamespaceOf(ISymbol symbol);
}
