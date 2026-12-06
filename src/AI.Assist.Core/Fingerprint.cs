using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// A fingerprint answers one question: would the same inputs give the same map? It covers the sources,
/// the references, the preprocessor symbols, the language version and the configuration files that
/// change the meaning of the sources, so a change of <c>.editorconfig</c> or
/// <c>Directory.Build.props</c> invalidates the map instead of silently keeping it.
/// </summary>
public interface IFingerprintBuilder
{
    string Build(IndexRequest request);
}

public sealed class FingerprintBuilder : IFingerprintBuilder
{
    public string Build(IndexRequest request)
    {
        var baseDirectory = MapPaths.TrimTrailingSlash(request.BaseDirectory);
        var parts = new List<string>
        {
            "schema=" + NdJson.ToInvariant(MapSchema.SchemaVersion),
            "language=" + (request.LanguageVersion ?? string.Empty),
            "project=" + MapPaths.Normalize(request.ProjectPath)
        };

        var symbols = new List<string>(request.PreprocessorSymbols);
        symbols.Sort(StringComparer.Ordinal);
        parts.Add("define=" + string.Join(";", symbols));

        var files = new List<string>(request.SourceFiles);
        files.Sort(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            var relative = MapPaths.Relative(baseDirectory, file);
            parts.Add("src=" + relative + ":" + (info.Exists ? Hashing.Sha256(File.ReadAllBytes(file)) : "missing"));
        }

        var references = new List<string>(request.ReferencePaths);
        references.Sort(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            var info = new FileInfo(reference);
            var relative = MapPaths.Relative(baseDirectory, reference);
            parts.Add("ref=" + relative + ":" + (info.Exists ? info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing"));
        }

        var configuration = new List<string>(request.ConfigurationFiles);
        configuration.Sort(StringComparer.Ordinal);
        foreach (var file in configuration)
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                continue;
            }

            var relative = MapPaths.Relative(baseDirectory, file);
            parts.Add("cfg=" + relative + ":" + Hashing.Sha256(File.ReadAllBytes(file)));
        }

        return Hashing.OfSet(parts);
    }

    /// <summary>
    /// The configuration files that win for a project: every <c>.editorconfig</c> and
    /// <c>Directory.Build.props</c> from the project directory up to the repository root, plus the
    /// project file itself.
    /// </summary>
    public static IEnumerable<string> ConfigurationFiles(string projectDirectory, string repositoryRoot)
    {
        var root = MapPaths.TrimTrailingSlash(repositoryRoot);
        var current = MapPaths.TrimTrailingSlash(projectDirectory);
        while (true)
        {
            foreach (var name in new[] { ".editorconfig", "Directory.Build.props" })
            {
                var candidate = current + "/" + name;
                if (File.Exists(candidate))
                {
                    yield return candidate;
                }
            }

            if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            var parent = MapPaths.DirectoryOf(current);
            if (parent.Length == 0 || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            current = parent;
        }
    }
}
