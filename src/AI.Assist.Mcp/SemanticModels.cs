using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Mcp;

/// <summary>
/// The semantic models a session has already asked for, so a second question about the same tree of the
/// same compilation does not bind the code again.
/// </summary>
/// <remarks>
/// Building a semantic model is the expensive part of a binding question, and the questions come in
/// pairs: an <c>outline</c> and the <c>symbol_at</c> that follows it walk the same tree, and without a
/// cache each of them pays for the whole binding again.
/// <para>
/// The cache is keyed by the compilation itself and not by a path or a generation. A load produces a new
/// compilation object, so every model of the previous one becomes unreachable at once: the invalidation
/// is not a step somebody has to remember to take, it is a consequence of the key. The compilation is
/// held weakly, so a dropped session leaves no model behind that would keep it alive.
/// </para>
/// </remarks>
public interface ISemanticModels
{
    /// <summary>
    /// The semantic model of one tree of one compilation, from the cache when it is already there. A tree
    /// that belongs to another compilation is a programming error and throws, because a model of the
    /// wrong compilation answers about code that is not being asked about.
    /// </summary>
    SemanticModel Get(CSharpCompilation compilation, SyntaxTree tree);
}

/// <summary>The models of every compilation a session has bound so far.</summary>
public sealed class SemanticModels : ISemanticModels
{
    private readonly ConditionalWeakTable<Compilation, ModelSet> _sets = new();

    public SemanticModel Get(CSharpCompilation compilation, SyntaxTree tree)
    {
        return _sets.GetValue(compilation, _ => new ModelSet()).Of(compilation, tree);
    }

    /// <summary>
    /// The models of one compilation, built one tree at a time. The lock is there because the server may
    /// answer two questions about one project at once, and a dictionary read while another writes is the
    /// one failure that costs nothing to avoid.
    /// </summary>
    private sealed class ModelSet
    {
        private readonly Dictionary<SyntaxTree, SemanticModel> _models = new(ReferenceComparer<SyntaxTree>.Instance);
        private readonly object _gate = new();

        public SemanticModel Of(Compilation compilation, SyntaxTree tree)
        {
            lock (_gate)
            {
                if (_models.TryGetValue(tree, out var model))
                {
                    return model;
                }

                model = compilation.GetSemanticModel(tree);
                _models[tree] = model;
                return model;
            }
        }
    }
}

/// <summary>
/// A comparer of two references. A syntax tree is the identity of a file of one compilation, and the
/// cache is keyed by that identity: a comparer that looked into the tree would be a scan of the whole
/// file for every lookup.
/// </summary>
/// <typeparam name="T">The type of the compared objects.</typeparam>
public sealed class ReferenceComparer<T> : IEqualityComparer<T>
    where T : class
{
    public static ReferenceComparer<T> Instance { get; } = new();

    public bool Equals(T? left, T? right) => ReferenceEquals(left, right);

    public int GetHashCode(T value) => RuntimeHelpers.GetHashCode(value);
}
