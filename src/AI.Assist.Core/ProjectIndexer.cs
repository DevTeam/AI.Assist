using System.Threading;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>
/// Extracts the code map of one project from a list of files. The compilation is built in memory from
/// the file and reference lists the caller passes. The extraction itself lives in
/// <see cref="CompilationIndexer"/>, which the source generator shares.
/// </summary>
public sealed class ProjectIndexer : IProjectIndexer
{
    private readonly IProjectCompiler _projectCompiler;
    private readonly ICompilationIndexer _compilationIndexer;

    public ProjectIndexer(IProjectCompiler projectCompiler, ICompilationIndexer compilationIndexer)
    {
        _projectCompiler = projectCompiler;
        _compilationIndexer = compilationIndexer;
    }

    public IndexResult Index(IndexRequest request, CancellationToken cancellationToken)
    {
        var compilation = _projectCompiler.Compile(request, cancellationToken);
        return Index(compilation, request, cancellationToken);
    }

    public IndexResult Index(Compilation compilation, IndexRequest request, CancellationToken cancellationToken)
    {
        var result = _compilationIndexer.Index(compilation, request, cancellationToken);
        result.Revision = request.Revision;
        return result;
    }
}
