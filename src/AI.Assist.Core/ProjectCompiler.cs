using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Core;

/// <summary>
/// Builds the compilation of a request from a file list, so the result does not depend on a loaded
/// workspace, an SDK probe or the current directory.
/// </summary>
public sealed class ProjectCompiler : IProjectCompiler
{
    private readonly ILanguageVersionParser _languageVersions;
    private readonly IOutputKinds _outputKinds;

    public ProjectCompiler(ILanguageVersionParser languageVersions, IOutputKinds outputKinds)
    {
        _languageVersions = languageVersions;
        _outputKinds = outputKinds;
    }

    public CSharpCompilation Compile(IndexRequest request, CancellationToken cancellationToken)
    {
        var parseOptions = new CSharpParseOptions(
            _languageVersions.Parse(request.LanguageVersion),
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
                _outputKinds.Parse(request.OutputType),
                nullableContextOptions: NullableContextOptions.Enable,
                optimizationLevel: OptimizationLevel.Debug));    }

    private IEnumerable<string> Ordered(IEnumerable<string> values)
    {
        var list = new List<string>(values);
        list.Sort(StringComparer.Ordinal);
        return list;
    }
}
