using System.Threading;
using Microsoft.CodeAnalysis;

namespace AI.Assist.Core;

/// <summary>Indexes one project. An interface, so a task, the CLI and a test use the same contract.</summary>
public interface IProjectIndexer
{
    IndexResult Index(IndexRequest request, CancellationToken cancellationToken);

    IndexResult Index(Compilation compilation, IndexRequest request, CancellationToken cancellationToken);
}
