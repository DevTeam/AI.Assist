using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Writes the work directory of one project: <c>obj/ai/&lt;Project&gt;/symbols.ndjson</c>,
/// <c>files.ndjson</c> and <c>manifest.json</c>. Every file is written whole and last, so a build
/// that fails halfway never leaves a map the reader would trust.
/// </summary>
public sealed class MapWriter
{
    public ProjectManifest Write(string workDirectory, IndexResult result, string generatorVersion)
    {
        var manifest = Manifest(result, generatorVersion, out var symbols, out var files);
        var symbolsPath = Path.Combine(workDirectory, MapSchema.SymbolsFileName);
        var filesPath = Path.Combine(workDirectory, MapSchema.FilesFileName);
        var manifestPath = Path.Combine(workDirectory, MapSchema.ProjectManifestFileName);

        NdJson.WriteText(symbolsPath, symbols);
        NdJson.WriteText(filesPath, files);
        NdJson.WriteText(manifestPath, NdJson.Serialize(manifest) + "\n");
        return manifest;
    }

    /// <summary>
    /// The same three files as text, without touching the disk. A caller that has to decide whether it
    /// needs to write at all builds them once and compares them with what is already there.
    /// </summary>
    public MapFiles Render(IndexResult result, string generatorVersion)
    {
        var contents = new List<string>(Contents(result, generatorVersion));
        return new MapFiles(FileNames, contents);
    }

    /// <summary>Writes files prepared by <see cref="Render"/> whole and last, in their documented order.</summary>
    public void WriteFiles(string workDirectory, MapFiles files)
    {
        for (var i = 0; i < files.Names.Count; i++)
        {
            NdJson.WriteText(Path.Combine(workDirectory, files.Names[i]), files.Contents[i]);
        }
    }

    /// <summary>The names of the files of a map, in the order they are written.</summary>
    public static readonly string[] FileNames =
    {
        MapSchema.SymbolsFileName,
        MapSchema.FilesFileName,
        MapSchema.ProjectManifestFileName
    };

    private static IEnumerable<string> Contents(IndexResult result, string generatorVersion)
    {
        var manifest = Manifest(result, generatorVersion, out var symbols, out var files);
        return new[] { symbols, files, NdJson.Serialize(manifest) + "\n" };
    }

    private static ProjectManifest Manifest(IndexResult result, string generatorVersion, out string symbols, out string files)
    {
        int symbolCount;
        symbols = NdJson.SerializeAll(result.Symbols, CompareSymbols, out symbolCount);

        int fileCount;
        files = NdJson.SerializeAll(result.Files, CompareFiles, out fileCount);

        return new ProjectManifest
        {
            SchemaVersion = MapSchema.SchemaVersion,
            GeneratorVersion = generatorVersion,
            Project = result.Project,
            ProjectPath = result.ProjectPath,
            Role = result.Role,
            Fingerprint = result.Fingerprint,
            Revision = result.Revision,
            Files = fileCount,
            Symbols = symbolCount
        };
    }

    /// <summary>
    /// Symbols are ordered by documentation id: stable across a rename of a file and unique within a
    /// project. This is the only order a reader may rely on.
    /// </summary>
    public static int CompareSymbols(SymbolEntry left, SymbolEntry right) =>
        string.CompareOrdinal(left.Id, right.Id);

    public static int CompareFiles(FileCard left, FileCard right) =>
        string.CompareOrdinal(left.Path, right.Path);

    public static string WorkDirectory(string repositoryRoot, string projectName) =>
        Path.Combine(repositoryRoot, MapSchema.WorkDirectory.Replace('/', Path.DirectorySeparatorChar), MapPaths.Sanitize(projectName));

    /// <summary>Reads the work directory of one project back; used by the CLI and by tests.</summary>
    public static IndexResult Read(string workDirectory)
    {
        var result = new IndexResult();
        var manifestPath = Path.Combine(workDirectory, MapSchema.ProjectManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return result;
        }

        var manifest = NdJson.Read<ProjectManifest>(manifestPath);
        if (manifest.Length == 0)
        {
            return result;
        }

        result.Project = manifest[0].Project;
        result.ProjectPath = manifest[0].ProjectPath;
        result.Role = manifest[0].Role;
        result.Fingerprint = manifest[0].Fingerprint;
        result.Revision = manifest[0].Revision;

        foreach (var symbol in NdJson.Read<SymbolEntry>(Path.Combine(workDirectory, MapSchema.SymbolsFileName)))
        {
            result.Symbols.Add(symbol);
        }

        foreach (var card in NdJson.Read<FileCard>(Path.Combine(workDirectory, MapSchema.FilesFileName)))
        {
            result.Files.Add(card);
        }

        return result;
    }

    /// <summary>Every project work directory of a repository, in ordinal order of its name.</summary>
    public static List<string> EnumerateWorkDirectories(string repositoryRoot)
    {
        // Each project writes obj/ai/<Project> next to its own project file, so a solution keeps one
        // map per project and the map of a nested folder stays where it belongs.
        var result = new List<string>();
        foreach (var obj in EnumerateDirectories(repositoryRoot, 0))
        {
            if (!string.Equals(Path.GetFileName(obj), "obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var ai = Path.Combine(obj, "ai");
            if (!Directory.Exists(ai))
            {
                continue;
            }

            var children = new List<string>(Directory.GetDirectories(ai));
            children.Sort(StringComparer.Ordinal);
            foreach (var child in children)
            {
                if (File.Exists(Path.Combine(child, MapSchema.ProjectManifestFileName)))
                {
                    result.Add(child);
                }
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// Every directory below a root, skipping the ones a version control system and a package manager
    /// own: a map never lives there, and walking them would make the command slow on a large repository.
    /// </summary>
    private static IEnumerable<string> EnumerateDirectories(string root, int depth)
    {
        yield return root;
        if (depth >= 12)
        {
            yield break;
        }

        string[] children;
        try
        {
            children = Directory.GetDirectories(root);
        }
        catch (UnauthorizedAccessException)
        {
            yield break;
        }
        catch (IOException)
        {
            yield break;
        }

        Array.Sort(children, StringComparer.Ordinal);
        foreach (var child in children)
        {
            var name = Path.GetFileName(child);
            if (string.Equals(name, ".git", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var nested in EnumerateDirectories(child, depth + 1))
            {
                yield return nested;
            }
        }
    }
}
