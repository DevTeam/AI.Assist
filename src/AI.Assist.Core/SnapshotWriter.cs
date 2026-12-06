using System;
using System.Collections.Generic;
using System.IO;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Writes the committed snapshot into <c>.ai/</c>: the map, one symbol file per project, the file
/// cards and the manifest. The snapshot is what a fresh clone and a blind agent read, so it is
/// written only on an explicit command.
/// </summary>
public sealed class SnapshotWriter
{
    public SolutionManifest Write(string repositoryRoot, SolutionMap map, string generatorVersion, int budget)
    {
        var snapshot = Path.Combine(repositoryRoot, MapSchema.SnapshotDirectory);
        var symbolsDirectory = Path.Combine(snapshot, "symbols");

        var rendered = new MapRenderer(budget).Render(map);
        NdJson.WriteText(Path.Combine(snapshot, MapSchema.MapFileName), rendered.Text);

        var symbolFiles = new List<string>();
        int fileCount;
        NdJson.Write(Path.Combine(snapshot, MapSchema.FilesFileName), map.Files, MapWriter.CompareFiles, out fileCount);
        foreach (var project in map.Projects)
        {
            var name = MapPaths.Sanitize(project.Project) + ".ndjson";
            int count;
            NdJson.Write(Path.Combine(symbolsDirectory, name), project.Symbols, MapWriter.CompareSymbols, out count);
            symbolFiles.Add("symbols/" + name);
        }

        symbolFiles.Sort(StringComparer.Ordinal);

        var projects = new List<ProjectManifest>();
        foreach (var project in map.Projects)
        {
            projects.Add(new ProjectManifest
            {
                SchemaVersion = MapSchema.SchemaVersion,
                GeneratorVersion = generatorVersion,
                Project = project.Project,
                ProjectPath = project.ProjectPath,
                Role = project.Role,
                Fingerprint = project.Fingerprint,
                Revision = map.Revision,
                Files = project.Files.Count,
                Symbols = project.Symbols.Count
            });
        }

        var manifest = new SolutionManifest
        {
            SchemaVersion = MapSchema.SchemaVersion,
            GeneratorVersion = generatorVersion,
            Revision = map.Revision,
            Fingerprint = map.Fingerprint,
            Projects = projects.ToArray(),
            MapChars = rendered.Text.Length,
            MapEntries = rendered.Entries,
            SymbolFiles = symbolFiles.ToArray()
        };

        NdJson.WriteText(
            Path.Combine(snapshot, MapSchema.SolutionManifestFileName),
            NdJson.Serialize(manifest) + "\n");

        // Remove a symbol file of a project that no longer exists, so the snapshot never claims a
        // project the solution does not have.
        if (Directory.Exists(symbolsDirectory))
        {
            var known = new HashSet<string>(symbolFiles, StringComparer.OrdinalIgnoreCase);
            var existing = new List<string>(Directory.GetFiles(symbolsDirectory, "*.ndjson"));
            existing.Sort(StringComparer.Ordinal);
            foreach (var file in existing)
            {
                var relative = "symbols/" + Path.GetFileName(file);
                if (!known.Contains(relative))
                {
                    File.Delete(file);
                }
            }
        }

        return manifest;
    }

    public static SolutionManifest? Read(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, MapSchema.SnapshotDirectory, MapSchema.SolutionManifestFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var manifest = NdJson.Read<SolutionManifest>(path);
        return manifest.Length == 0 ? null : manifest[0];
    }

    public static string BlockPath(string repositoryRoot) =>
        Path.Combine(repositoryRoot, MapSchema.SnapshotDirectory, MapSchema.BlockFileName);

    public static void WriteBlock(string repositoryRoot, string block) =>
        NdJson.WriteText(BlockPath(repositoryRoot), block);

    public static string? ReadBlock(string repositoryRoot)
    {
        var path = BlockPath(repositoryRoot);
        return File.Exists(path) ? NdJson.ReadText(path) : null;
    }
}
