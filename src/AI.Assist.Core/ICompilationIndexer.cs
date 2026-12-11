using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>
/// Extracts the map of one project from a Roslyn compilation. The extraction knows nothing about how
/// the compilation was obtained, so the MSBuild task (which builds one from a file list) and the
/// source generator (which is handed the real one of the IDE) describe a project the same way.
/// </summary>
public interface ICompilationIndexer
{
    /// <summary>The suffixes assigned to a compilation whose assembly has no version.</summary>
    string DefaultGeneratorVersion { get; }

    /// <summary>
    /// Indexes a compilation. <paramref name="request"/> supplies the project identity, the paths and
    /// the role; its source and reference lists are not read, because the compilation is the truth.
    /// </summary>
    IndexResult Index(Compilation compilation, IndexRequest request, CancellationToken cancellationToken);

    /// <summary>Indexes the compilation, taking the text of a source from <paramref name="texts"/>.</summary>
    IndexResult Index(
        Compilation compilation,
        IndexRequest request,
        IReadOnlyDictionary<string, string> texts,
        CancellationToken cancellationToken);

    /// <summary>The documentation ids of the declarations of one syntax tree, ordered by ordinal.</summary>
    List<string> DeclarationIds(Compilation compilation, SyntaxTree tree, CancellationToken cancellationToken);

    /// <summary>The text of a source the compilation holds, or <c>null</c> for a file it does not.</summary>
    string? TextOf(Compilation compilation, string path);
}
