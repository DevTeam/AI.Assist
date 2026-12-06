using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AI.Assist.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Core;

/// <summary>
/// Extracts the code map of one project from a list of files. The compilation is built in memory from
/// the file and reference lists the caller passes, so the result does not depend on a loaded
/// workspace, an SDK probe or the current directory. The extraction itself lives in
/// <see cref="CompilationIndexer"/>, which the source generator shares.
/// </summary>
public sealed class ProjectIndexer : IProjectIndexer
{
    private readonly IFingerprintBuilder _fingerprintBuilder;

    public ProjectIndexer(IFingerprintBuilder fingerprintBuilder)
    {
        _fingerprintBuilder = fingerprintBuilder;
    }

    public IndexResult Index(IndexRequest request, CancellationToken cancellationToken)
    {
        var compilation = Compile(request, cancellationToken);
        return Index(compilation, request, cancellationToken);
    }

    /// <summary>
    /// Indexes an already built compilation. <see cref="Compile(IndexRequest, CancellationToken)"/>
    /// produces the same one from a file list, which is what the MSBuild task does.
    /// </summary>
    public IndexResult Index(Compilation compilation, IndexRequest request, CancellationToken cancellationToken)
    {
        var result = new CompilationIndexer().Index(compilation, request, cancellationToken);
        result.Revision = request.Revision;
        return result;
    }

    /// <summary>
    /// The compilation of a request: the sources parsed with its language version and preprocessor
    /// symbols, over the references it resolved.
    /// </summary>
    public static CSharpCompilation Compile(IndexRequest request, CancellationToken cancellationToken)
    {
        var parseOptions = new CSharpParseOptions(
            LanguageVersionEx.Parse(request.LanguageVersion),
            preprocessorSymbols: request.PreprocessorSymbols);

        var trees = new List<SyntaxTree>();
        foreach (var file in Ordered(request.SourceFiles))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = File.ReadAllText(file);
            trees.Add(CSharpSyntaxTree.ParseText(text, parseOptions, path: file, cancellationToken: cancellationToken));
        }

        var references = new List<MetadataReference>();
        foreach (var reference in Ordered(request.ReferencePaths))
        {
            // A missing reference is reported by the extraction through the diagnostics of the
            // compilation itself; the map of what still binds is more useful than no map.
            if (File.Exists(reference))
            {
                references.Add(MetadataReference.CreateFromFile(reference));
            }
        }

        return CSharpCompilation.Create(
            request.ProjectName,
            trees,
            references,
            new CSharpCompilationOptions(
                OutputKinds.Parse(request.OutputType),
                nullableContextOptions: NullableContextOptions.Enable,
                optimizationLevel: OptimizationLevel.Debug));
    }

    private static IEnumerable<string> Ordered(IEnumerable<string> values)
    {
        var list = new List<string>(values);
        list.Sort(StringComparer.Ordinal);
        return list;
    }
}
