using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>
/// Collects the documentation ids a declaration refers to. A reference is taken from the signature
/// and from the body, so a change of a declaration also shows the code that uses it.
/// </summary>
public interface ISymbolEdges
{
    /// <summary>
    /// Fills <paramref name="ids"/> with the declarations <paramref name="declaration"/> refers to.
    /// </summary>
    /// <param name="declaration">The declaration whose text is scanned.</param>
    /// <param name="model">The semantic model of the syntax tree of the declaration.</param>
    /// <param name="localNames">
    /// Ids of this project grouped by simple name. A name that is unknown here is skipped, which keeps
    /// the scan cheap; when <paramref name="referencedAssemblies"/> is non-empty the filter is not
    /// applied, because a symbol of another project has a name this project never declares.
    /// </param>
    /// <param name="referencedAssemblies">Assembly names of the project references; empty means local only.</param>
    /// <param name="ids">The ids to add to.</param>
    void CollectReferences(
        SyntaxNode declaration,
        SemanticModel model,
        IReadOnlyDictionary<string, IReadOnlyList<string>> localNames,
        IReadOnlyCollection<string> referencedAssemblies,
        HashSet<string> ids);

    /// <summary>Groups declaration ids by simple name, sorted with the ordinal comparer.</summary>
    Dictionary<string, IReadOnlyList<string>> BuildNameIndex(IEnumerable<string> ids);

    /// <summary>The simple name of a documentation id: no prefix, arity, parameter list or member path.</summary>
    string SimpleNameOf(string id);
}
