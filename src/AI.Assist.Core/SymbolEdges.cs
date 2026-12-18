using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AI.Assist.Core;

/// <summary>
/// Collects the documentation ids a declaration refers to. A reference is taken from the signature
/// and from the body, so a change of a declaration also shows the code that uses it.
/// </summary>
public sealed class SymbolEdges : ISymbolEdges
{
    public void CollectReferences(
        SyntaxNode declaration,
        SemanticModel model,
        IReadOnlyDictionary<string, IReadOnlyList<string>> localNames,
        IReadOnlyCollection<string> referencedAssemblies,
        HashSet<string> ids)
    {
        var ownAssembly = model.Compilation.AssemblyName ?? string.Empty;
        var useNameFilter = referencedAssemblies.Count == 0;

        foreach (var node in declaration.DescendantNodesAndSelf())
        {
            string? name = null;
            if (node is IdentifierNameSyntax identifier)
            {
                name = identifier.Identifier.ValueText;
            }
            else if (node is GenericNameSyntax generic)
            {
                name = generic.Identifier.ValueText;
            }

            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (useNameFilter && !localNames.ContainsKey(name!))
            {
                continue;
            }

            var symbol = model.GetSymbolInfo(node).Symbol;
            if (symbol == null)
            {
                continue;
            }

            var method = symbol as IMethodSymbol;
            if (method != null && method.ReducedFrom != null)
            {
                symbol = method.ReducedFrom;
            }

            var definition = symbol.OriginalDefinition;
            var assembly = definition.ContainingAssembly?.Name;
            if (!string.IsNullOrEmpty(assembly)
                && !string.Equals(assembly, ownAssembly, StringComparison.OrdinalIgnoreCase)
                && !ContainsAssembly(referencedAssemblies, assembly!))
            {
                // A framework or package type is not a part of the map.
                continue;
            }

            var id = DocumentationCommentId.CreateDeclarationId(definition);
            if (!string.IsNullOrEmpty(id))
            {
                ids.Add(id!);
                continue;
            }

            // A member of a constructed generic type or of an alias has no id of its own; its
            // containing type is still a useful edge.
            var container = definition.ContainingType;
            if (container != null)
            {
                var containerId = DocumentationCommentId.CreateDeclarationId(container);
                if (!string.IsNullOrEmpty(containerId))
                {
                    ids.Add(containerId!);
                }
            }
        }
    }

    public Dictionary<string, IReadOnlyList<string>> BuildNameIndex(IEnumerable<string> ids)
    {
        var mutable = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            var name = SimpleNameOf(id);
            if (name.Length == 0)
            {
                continue;
            }

            List<string>? list;
            if (!mutable.TryGetValue(name, out list))
            {
                list = new List<string>();
                mutable[name] = list;
            }

            list.Add(id);
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var pair in mutable)
        {
            pair.Value.Sort(StringComparer.Ordinal);
            result[pair.Key] = pair.Value.ToArray();
        }

        return result;
    }

    public string SimpleNameOf(string id)
    {
        if (id.Length < 3)
        {
            return string.Empty;
        }

        var body = id.Substring(2);
        var parenthesis = body.IndexOf('(');
        if (parenthesis >= 0)
        {
            body = body.Substring(0, parenthesis);
        }

        var dot = body.LastIndexOf('.');
        if (dot >= 0)
        {
            body = body.Substring(dot + 1);
        }

        var tilde = body.IndexOf('~');
        if (tilde >= 0)
        {
            body = body.Substring(0, tilde);
        }

        // A source identifier never carries the arity, and a base list writes a generic type by its bare
        // name: a key that keeps `1 would match no identifier of the declaration and every edge to a
        // generic type of the same project would be lost.
        var tick = body.IndexOf('`');
        if (tick > 0)
        {
            body = body.Substring(0, tick);
        }

        return body;
    }

    private bool ContainsAssembly(IReadOnlyCollection<string> assemblies, string name)
    {
        foreach (var assembly in assemblies)
        {
            if (string.Equals(assembly, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
