using System;
using System.Collections.Generic;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using AI.Assist.Tests.Integration;

namespace AI.Assist.Tests;

/// <summary>
/// Indexes C# text of a temporary repository with the real Roslyn path of the map. It is an object
/// rather than a static helper because a test holds the services it exercises, exactly as a consumer of
/// the composition holds them: a failure then points at one implementation, not at a global.
/// </summary>
public sealed class IndexingHarness
{
    private readonly FrameworkReferences _framework;

    public IndexingHarness()
    {
        Services = new TestServices();
        _framework = new FrameworkReferences();
    }

    public TestServices Services { get; }

    /// <summary>Indexes one file, <c>src/Order.cs</c>, of a fresh repository as a source project.</summary>
    public IndexResult Index(TempRepo repo, string source, string role = "src")
    {
        var file = repo.Write("src/Order.cs", source);
        var request = new IndexRequest(Services.Paths)
        {
            ProjectName = "Sample.Core",
            ProjectPath = "src/Sample.Core.csproj",
            BaseDirectory = repo.Root,
            LanguageVersion = "latest",
            OutputType = "Library",
            Role = role
        };

        request.SourceFiles.Add(file);
        foreach (var reference in _framework.Paths())
        {
            request.ReferencePaths.Add(reference);
        }

        return Services.ProjectIndexer.Index(request, default);
    }

    /// <summary>The entry of a documentation id, or <c>null</c> when the map has no such declaration.</summary>
    public SymbolEntry? Find(IndexResult result, string id)
    {
        foreach (var symbol in result.Symbols)
        {
            if (string.Equals(symbol.Id, id, StringComparison.Ordinal))
            {
                return symbol;
            }
        }

        return null;
    }

    /// <summary>The ids of a map in the order a reader may rely on.</summary>
    public IEnumerable<string> Ids(IndexResult result)
    {
        var ids = new List<string>();
        foreach (var symbol in result.Symbols)
        {
            ids.Add(symbol.Id);
        }

        ids.Sort(StringComparer.Ordinal);
        return ids;
    }
}
