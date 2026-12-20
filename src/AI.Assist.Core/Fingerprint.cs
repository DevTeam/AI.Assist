using System;
using System.Collections.Generic;
using System.IO;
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

    /// <summary>
    /// The fingerprint of the inputs, with the text of a source taken from
    /// <paramref name="sourceText"/> when it returns one. A source generator indexes the buffer of an
    /// editor, which may differ from the file on disk; the fingerprint has to describe the same text as
    /// the map, or a second edit before a save would look like no edit at all.
    /// </summary>
    string Build(IndexRequest request, Func<string, string?> sourceText);

    /// <summary>
    /// The configuration files that win for a project: every <c>.editorconfig</c>,
    /// <c>Directory.Build.props</c> and <c>Directory.Build.targets</c> from the project directory up
    /// to the repository root, plus every <c>.globalconfig</c> of the same directories. The task calls
    /// this itself: an item list filled inside an MSBuild target is not visible to the up-to-date
    /// check of that target, so a repository that adds a <c>.editorconfig</c> would keep a map built
    /// with the old rules.
    /// </summary>
    IReadOnlyList<string> ConfigurationFiles(string projectDirectory, string repositoryRoot);

    /// <summary>
    /// The configuration files an MSBuild build can read only from a file system it shares with the
    /// compiler. A source generator has neither a project directory nor a repository root, so the
    /// targets pass it the same list as a property, computed by this service inside the build.
    /// </summary>
    string ConfigurationFileList(string projectDirectory, string repositoryRoot);
}

/// <summary>The fingerprint of the inputs of a map.</summary>
public sealed class FingerprintBuilder : IFingerprintBuilder
{
    /// <summary>The file names whose content changes how a source is parsed or bound.</summary>
    private readonly string[] _configurationNames =
    {
        ".editorconfig",
        ".globalconfig",
        "Directory.Build.props",
        "Directory.Build.targets"
    };

    private readonly IHashing _hashing;
    private readonly IMapPaths _paths;
    private readonly INdJson _ndJson;

    public FingerprintBuilder(IHashing hashing, IMapPaths paths, INdJson ndJson)
    {
        _hashing = hashing;
        _paths = paths;
        _ndJson = ndJson;
    }

    public string Build(IndexRequest request) => Build(request, _ => null);

    public string Build(IndexRequest request, Func<string, string?> sourceText)
    {
        var baseDirectory = _paths.TrimTrailingSlash(request.BaseDirectory);
        var parts = new List<string>
        {
            "schema=" + _ndJson.ToInvariant(IMapSchema.SchemaVersion),
            "language=" + request.LanguageVersion,
            "project=" + _paths.Normalize(request.ProjectPath)
        };

        var symbols = new List<string>(request.PreprocessorSymbols);
        symbols.Sort(StringComparer.Ordinal);
        parts.Add("define=" + string.Join(";", symbols));

        var files = new List<string>(request.SourceFiles);
        files.Sort(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var relative = _paths.Relative(baseDirectory, file);
            var text = sourceText(file);
            string hash;
            if (text != null)
            {
                hash = _hashing.Sha256(text);
            }
            else
            {
                // The hash is over the text without a byte order mark, exactly as the generator hashes
                // the text of a syntax tree. Hashing the raw bytes instead made a file saved with a BOM
                // look changed after every build, because the task and the generator disagreed.
                var info = new FileInfo(file);
                hash = info.Exists ? _hashing.Sha256(File.ReadAllText(file)) : "missing";
            }

            parts.Add("src=" + relative + ":" + hash);
        }

        var references = new List<string>(request.ReferencePaths);
        references.Sort(StringComparer.Ordinal);
        foreach (var reference in references)
        {
            var info = new FileInfo(reference);
            var relative = _paths.Relative(baseDirectory, reference);
            parts.Add("ref=" + relative + ":" + (info.Exists ? _ndJson.ToInvariant(info.Length) : "missing"));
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

            var relative = _paths.Relative(baseDirectory, file);
            parts.Add("cfg=" + relative + ":" + _hashing.Sha256(File.ReadAllBytes(file)));
        }

        // The facts a container generator reports are an input of the map: a change of the graph
        // changes the rendered section and the copied file, so a build that only edited the
        // composition must not look like an unchanged project.
        foreach (var facts in DiFactsPaths.Candidates(request, _paths))
        {
            var info = new FileInfo(facts);
            if (!info.Exists)
            {
                continue;
            }

            parts.Add("di=" + _paths.FileName(facts) + ":" + _hashing.Sha256(File.ReadAllBytes(facts)));
            break;
        }

        return _hashing.OfSet(parts);
    }

    public IReadOnlyList<string> ConfigurationFiles(string projectDirectory, string repositoryRoot)
    {
        var result = new List<string>();
        var root = _paths.TrimTrailingSlash(repositoryRoot);
        var current = _paths.TrimTrailingSlash(projectDirectory);
        while (true)
        {
            foreach (var name in _configurationNames)
            {
                var candidate = current + "/" + name;
                if (File.Exists(candidate))
                {
                    result.Add(candidate);
                }
            }

            current = Parent(current, root);
            if (current.Length == 0)
            {
                return result;
            }
        }
    }

    public string ConfigurationFileList(string projectDirectory, string repositoryRoot)
    {
        var files = new List<string>(ConfigurationFiles(projectDirectory, repositoryRoot));
        files.Sort(StringComparer.Ordinal);
        return string.Join(";", files);
    }

    private string Parent(string current, string root)
    {
        if (string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var parent = _paths.DirectoryOf(current);
        if (parent.Length == 0 || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return parent;
    }
}
