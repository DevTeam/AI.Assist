using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Writes the committed snapshot into <c>.ai/</c>: the map, one symbol file per project, the file
/// cards and the manifest. The snapshot is what a fresh clone and a blind agent read, so it is
/// written only on an explicit command.
/// </summary>
public interface ISnapshotWriter
{
    SolutionManifest Write(string repositoryRoot, SolutionMap map, string generatorVersion, int budget);

    SolutionManifest? Read(string repositoryRoot);

    string BlockPath(string repositoryRoot);

    void WriteBlock(string repositoryRoot, string block);

    string? ReadBlock(string repositoryRoot);
}

/// <summary>The writer of the committed snapshot.</summary>
public sealed class SnapshotWriter : ISnapshotWriter
{
    private readonly INdJson _ndJson;
    private readonly IMapPaths _paths;
    private readonly IMapRenderer _renderer;
    private readonly IMapWriter _mapWriter;

    public SnapshotWriter(INdJson ndJson, IMapPaths paths, IMapRenderer renderer, IMapWriter mapWriter)
    {
        _ndJson = ndJson;
        _paths = paths;
        _renderer = renderer;
        _mapWriter = mapWriter;
    }

    public SolutionManifest Write(string repositoryRoot, SolutionMap map, string generatorVersion, int budget)
    {
        var snapshot = System.IO.Path.Combine(repositoryRoot, IMapSchema.SnapshotDirectory);
        var symbolsDirectory = System.IO.Path.Combine(snapshot, "symbols");
        var diDirectory = System.IO.Path.Combine(snapshot, DiFactsSchema.Directory);

        var rendered = _renderer.Render(map, budget);
        _ndJson.WriteText(System.IO.Path.Combine(snapshot, IMapSchema.MapFileName), rendered.Text);

        var symbolFiles = new List<string>();
        int fileCount;
        _ndJson.Write(System.IO.Path.Combine(snapshot, IMapSchema.FilesFileName), map.Files, _mapWriter.CompareFiles, out fileCount);
        foreach (var project in map.Projects)
        {
            // The file of one framework carries its name: two frameworks of one project are two maps,
            // and a reader who opens one of them must not be shown the declarations of the other.
            var name = SymbolFileName(project.Project, project.Framework);
            int count;
            _ndJson.Write(System.IO.Path.Combine(symbolsDirectory, name), project.Symbols, _mapWriter.CompareSymbols, out count);
            symbolFiles.Add("symbols/" + name);
        }

        symbolFiles.Sort(System.StringComparer.Ordinal);

        // The facts are copied as the build wrote them, not re-rendered: the fingerprint inside the
        // file is the generator's own, and a reader that compares it with the work directory must see
        // the same bytes the build produced.
        var diFiles = new List<string>();
        foreach (var project in map.Projects)
        {
            if (!project.DiFacts.HasFacts)
            {
                continue;
            }

            var name = SymbolFileName(project.Project, project.Framework);
            _ndJson.WriteText(System.IO.Path.Combine(diDirectory, name), project.DiFacts.Text);
            diFiles.Add(DiFactsSchema.Directory + "/" + name);
        }

        diFiles.Sort(System.StringComparer.Ordinal);

        var projects = new List<ProjectManifest>();
        foreach (var project in map.Projects)
        {
            projects.Add(new ProjectManifest
            {
                SchemaVersion = IMapSchema.SchemaVersion,
                GeneratorVersion = generatorVersion,
                Project = project.Project,
                ProjectPath = project.ProjectPath,
                Framework = project.Framework,
                Role = project.Role,
                Fingerprint = project.Fingerprint,
                Revision = map.Revision,
                Files = project.Files.Count,
                Symbols = project.Symbols.Count,
                Di = project.DiFacts.Fingerprint,
                DiEntries = project.DiFacts.Entries
            });
        }

        var manifest = new SolutionManifest
        {
            SchemaVersion = IMapSchema.SchemaVersion,
            GeneratorVersion = generatorVersion,
            Revision = map.Revision,
            Fingerprint = map.Fingerprint,
            Projects = projects.ToArray(),
            MapChars = rendered.Text.Length,
            MapEntries = rendered.Entries,
            SymbolFiles = symbolFiles.ToArray(),
            DiFiles = diFiles.ToArray()
        };

        _ndJson.WriteText(
            System.IO.Path.Combine(snapshot, IMapSchema.SolutionManifestFileName),
            _ndJson.Serialize(manifest) + "\n");

        // Remove a symbol file of a project that no longer exists, so the snapshot never claims a
        // project the solution does not have.
        if (System.IO.Directory.Exists(symbolsDirectory))
        {
            var known = new HashSet<string>(symbolFiles, System.StringComparer.OrdinalIgnoreCase);
            var existing = new List<string>(System.IO.Directory.GetFiles(symbolsDirectory, "*.ndjson"));
            existing.Sort(System.StringComparer.Ordinal);
            foreach (var file in existing)
            {
                var relative = "symbols/" + System.IO.Path.GetFileName(file);
                if (!known.Contains(relative))
                {
                    System.IO.File.Delete(file);
                }
            }
        }

        // The facts directory is cleaned the same way and for the same reason: a composition of a
        // project that was removed must not stay in the snapshot as if it still existed.
        if (System.IO.Directory.Exists(diDirectory))
        {
            var known = new HashSet<string>(diFiles, System.StringComparer.OrdinalIgnoreCase);
            var existing = new List<string>(System.IO.Directory.GetFiles(diDirectory, "*.ndjson"));
            existing.Sort(System.StringComparer.Ordinal);
            foreach (var file in existing)
            {
                var relative = DiFactsSchema.Directory + "/" + System.IO.Path.GetFileName(file);
                if (!known.Contains(relative))
                {
                    System.IO.File.Delete(file);
                }
            }
        }

        return manifest;
    }

    public SolutionManifest? Read(string repositoryRoot)
    {
        var path = System.IO.Path.Combine(repositoryRoot, IMapSchema.SnapshotDirectory, IMapSchema.SolutionManifestFileName);
        if (!System.IO.File.Exists(path))
        {
            return null;
        }

        var manifest = _ndJson.Read<SolutionManifest>(path);
        return manifest.Length == 0 ? null : manifest[0];
    }

    public string BlockPath(string repositoryRoot) =>
        System.IO.Path.Combine(repositoryRoot, IMapSchema.SnapshotDirectory, IMapSchema.BlockFileName);

    /// <summary>
    /// The name of the symbols or facts file of one map: the project, and the framework when the
    /// project was built for several. A project of one framework keeps the name it always had.
    /// </summary>
    private string SymbolFileName(string project, string framework)
    {
        var name = _paths.Sanitize(project);
        if (!string.IsNullOrEmpty(framework))
        {
            name += "." + _paths.Sanitize(framework);
        }

        return name + ".ndjson";
    }

    public void WriteBlock(string repositoryRoot, string block) =>
        _ndJson.WriteText(BlockPath(repositoryRoot), block);

    public string? ReadBlock(string repositoryRoot)
    {
        var path = BlockPath(repositoryRoot);
        return System.IO.File.Exists(path) ? _ndJson.ReadText(path) : null;
    }
}
