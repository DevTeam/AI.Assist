using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Core;

/// <summary>
/// Builds the compilation of a request from a file list. An interface, so the task that indexes a
/// project from MSBuild items and a test that indexes sources of its own use the same compiler options.
/// </summary>
public interface IProjectCompiler
{
    /// <summary>
    /// The compilation of a request: the sources parsed with its language version and preprocessor
    /// symbols, over the references it resolved.
    /// </summary>
    CSharpCompilation Compile(IndexRequest request, CancellationToken cancellationToken);
}
