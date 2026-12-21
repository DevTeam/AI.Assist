using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Writes the work directory of one project: <c>obj/ai/&lt;Project&gt;/symbols.ndjson</c>,
/// <c>files.ndjson</c> and <c>manifest.json</c>. Every file is written whole and last, so a build
/// that fails halfway never leaves a map the reader would trust.
/// </summary>
public interface IMapWriter
{
    ProjectManifest Write(string workDirectory, IndexResult result, string generatorVersion);

    /// <summary>
    /// The same three files as text, without touching the disk. A caller that has to decide whether it
    /// needs to write at all builds them once and compares them with what is already there.
    /// </summary>
    MapFiles Render(IndexResult result, string generatorVersion);

    /// <summary>Writes files prepared by <see cref="Render"/> whole and last, in their documented order.</summary>
    void WriteFiles(string workDirectory, MapFiles files);

    /// <summary>The names of the files of a map, in the order they are written.</summary>
    IReadOnlyList<string> FileNames { get; }

    /// <summary>
    /// Symbols are ordered by documentation id: stable across a rename of a file and unique within a
    /// project. This is the only order a reader may rely on.
    /// </summary>
    int CompareSymbols(SymbolEntry left, SymbolEntry right);

    int CompareFiles(FileCard left, FileCard right);

    string WorkDirectory(string repositoryRoot, string projectName);

    /// <summary>
    /// The work directory of one framework of a project: <c>obj/ai/&lt;Project&gt;/&lt;framework&gt;</c>.
    /// A project built for several frameworks compiles one map per framework, and each of them needs
    /// a directory of its own or the last build wins.
    /// </summary>
    string WorkDirectory(string repositoryRoot, string projectName, string framework);

    /// <summary>
    /// Reads the work directory of one project back; used by the CLI and by tests. A map written by
    /// another version of the schema is not read: its records may mean something else, so an empty
    /// result means "not indexed" until a build of this schema rewrites it.
    /// </summary>
    IndexResult Read(string workDirectory);

    /// <summary>
    /// Every project work directory of a repository, in ordinal order of its name. When the root holds
    /// a solution file, only the projects that solution lists are returned: the snapshot describes the
    /// solution, and a sample or a scratch project built next to it is outside the map. A work
    /// directory of another schema version is never returned.
    /// </summary>
    List<string> EnumerateWorkDirectories(string repositoryRoot);
}

/// <summary>The writer of the work directory of one project.</summary>
public sealed class MapWriter : IMapWriter
{
    private readonly INdJson _ndJson;
    private readonly IMapPaths _paths;
    private readonly IDiFactsWriter _diFacts;

    public MapWriter(INdJson ndJson, IMapPaths paths, IDiFactsWriter diFacts)
    {
        _ndJson = ndJson;
        _paths = paths;
        _diFacts = diFacts;
    }

    public IReadOnlyList<string> FileNames { get; } = new[]
    {
        IMapSchema.SymbolsFileName,
        IMapSchema.FilesFileName,
        IMapSchema.ProjectManifestFileName
    };

    public ProjectManifest Write(string workDirectory, IndexResult result, string generatorVersion)
    {
        var manifest = Manifest(result, generatorVersion, out var symbols, out var files);
        var symbolsPath = Path.Combine(workDirectory, IMapSchema.SymbolsFileName);
        var filesPath = Path.Combine(workDirectory, IMapSchema.FilesFileName);
        var manifestPath = Path.Combine(workDirectory, IMapSchema.ProjectManifestFileName);

        _ndJson.WriteText(symbolsPath, symbols);
        _ndJson.WriteText(filesPath, files);

        // The facts are copied as the generator wrote them: the map never reformats another tool's
        // statement, so the fingerprint inside the file keeps matching what the build produced. A map
        // without facts keeps exactly the three files it had: the copy of a build when the container
        // still reported the graph is removed, so a reader never trusts a statement that no longer
        // holds. A file a container generator writes into the work directory itself is its own and
        // is left as it is: the source path of the facts tells the two apart.
        var factsPath = Path.Combine(workDirectory, IDiFactsSchema.FileName);
        if (result.DiFacts.HasFacts)
        {
            _ndJson.WriteText(factsPath, result.DiFacts.Text);
        }
        else if (File.Exists(factsPath) && !SameFile(factsPath, result.DiFacts.SourcePath))
        {
            File.Delete(factsPath);
        }

        _ndJson.WriteText(manifestPath, _ndJson.Serialize(manifest) + "\n");
        return manifest;
    }

    public MapFiles Render(IndexResult result, string generatorVersion)
    {
        var manifest = Manifest(result, generatorVersion, out var symbols, out var files);
        var manifestText = _ndJson.Serialize(manifest) + "\n";

        // The facts of a container generator travel with the map: a reader of the work directory finds
        // them under the name the format documents, and a map without facts keeps exactly the three
        // files it had before.
        if (result.DiFacts.HasFacts)
        {
            return new MapFiles(
                new[] { IMapSchema.SymbolsFileName, IMapSchema.FilesFileName, IMapSchema.ProjectManifestFileName, IDiFactsSchema.FileName },
                new[] { symbols, files, manifestText, result.DiFacts.Text });
        }

        return new MapFiles(FileNames, new[] { symbols, files, manifestText });
    }

    public void WriteFiles(string workDirectory, MapFiles files)
    {
        for (var i = 0; i < files.Names.Count; i++)
        {
            _ndJson.WriteText(Path.Combine(workDirectory, files.Names[i]), files.Contents[i]);
        }
    }

    public int CompareSymbols(SymbolEntry left, SymbolEntry right) =>
        string.CompareOrdinal(left.Id, right.Id);

    public int CompareFiles(FileCard left, FileCard right) =>
        string.CompareOrdinal(left.Path, right.Path);

    /// <summary>
    /// True when the path of the work directory and the path the facts were read from name one file.
    /// The comparison is canonical and case-insensitive the way paths of a project are on Windows.
    /// </summary>
    private bool SameFile(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        return string.Equals(_paths.Canonicalize(left), _paths.Canonicalize(right), StringComparison.OrdinalIgnoreCase);
    }

    public string WorkDirectory(string repositoryRoot, string projectName) =>
        WorkDirectory(repositoryRoot, projectName, string.Empty);

    public string WorkDirectory(string repositoryRoot, string projectName, string framework)
    {
        var project = Path.Combine(repositoryRoot, IMapSchema.WorkDirectory.Replace('/', Path.DirectorySeparatorChar), _paths.Sanitize(projectName));
        return string.IsNullOrEmpty(framework) ? project : Path.Combine(project, _paths.Sanitize(framework));
    }

    public IndexResult Read(string workDirectory)
    {
        var result = new IndexResult();
        var manifestPath = Path.Combine(workDirectory, IMapSchema.ProjectManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return result;
        }

        var manifest = _ndJson.Read<ProjectManifest>(manifestPath);
        if (manifest.Length == 0 || manifest[0].SchemaVersion != IMapSchema.SchemaVersion)
        {
            return result;
        }

        result.Project = manifest[0].Project;
        result.ProjectPath = manifest[0].ProjectPath;
        result.Framework = manifest[0].Framework;
        result.Role = manifest[0].Role;
        result.Fingerprint = manifest[0].Fingerprint;
        result.Revision = manifest[0].Revision;

        foreach (var symbol in _ndJson.Read<SymbolEntry>(Path.Combine(workDirectory, IMapSchema.SymbolsFileName)))
        {
            result.Symbols.Add(symbol);
        }

        foreach (var card in _ndJson.Read<FileCard>(Path.Combine(workDirectory, IMapSchema.FilesFileName)))
        {
            result.Files.Add(card);
        }

        // The facts of a container generator are a file of their own next to the map, so a command that
        // reads a work directory back has to carry them too: the task writes them on every build, and a
        // snapshot published from this read would otherwise lose what the build had reported.
        result.DiFacts = ReadDiFacts(workDirectory);

        return result;
    }

    private DiFactsAttachment ReadDiFacts(string workDirectory)
    {
        var path = Path.Combine(workDirectory, IDiFactsSchema.FileName);
        if (!File.Exists(path))
        {
            return DiFactsAttachment.None;
        }

        var text = _ndJson.ReadText(path);
        if (text.Length == 0)
        {
            return DiFactsAttachment.None;
        }

        // The assembly is not checked here: a work directory of a project holds the facts the build of
        // that project wrote, and a reader of the repository has no compilation to compare them with.
        var parsed = _diFacts.Parse(text, string.Empty);
        if (!parsed.Accepted)
        {
            return new DiFactsAttachment(new DiFacts(), string.Empty, string.Empty, "DI facts: " + parsed.Reason + " (" + _paths.FileName(path) + ")");
        }

        return new DiFactsAttachment(parsed.Facts, parsed.Fingerprint, text, string.Empty);
    }

    public List<string> EnumerateWorkDirectories(string repositoryRoot)
    {
        // Each project writes obj/ai/<Project> next to its own project file, and a project built for
        // several frameworks writes one directory per framework below it, so a solution keeps one map
        // per compilation and the map of a nested folder stays where it belongs.
        var scope = SolutionScope(repositoryRoot);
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
                if (IsInScope(repositoryRoot, child, scope))
                {
                    result.Add(child);
                }

                // A directory of a project built for several frameworks holds one map per framework.
                // Both cases are checked: an older flat map left next to the directories of a project
                // that now has several must not hide the maps a build writes today.
                var frameworks = new List<string>(Directory.GetDirectories(child));
                frameworks.Sort(StringComparer.Ordinal);
                foreach (var framework in frameworks)
                {
                    if (IsInScope(repositoryRoot, framework, scope))
                    {
                        result.Add(framework);
                    }
                }
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// True when a work directory holds a map of this schema version and, when the root has a solution,
    /// the project the map describes is one of the projects of that solution. A sample built with its
    /// own solution next to the repository solution, or a map left by an older schema, is not part of
    /// the snapshot.
    /// </summary>
    private bool IsInScope(string repositoryRoot, string directory, HashSet<string>? scope)
    {
        var manifestPath = Path.Combine(directory, IMapSchema.ProjectManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return false;
        }

        var manifest = _ndJson.Read<ProjectManifest>(manifestPath);
        if (manifest.Length == 0 || manifest[0].SchemaVersion != IMapSchema.SchemaVersion)
        {
            return false;
        }

        if (scope == null)
        {
            return true;
        }

        var projectPath = manifest[0].ProjectPath;
        if (string.IsNullOrEmpty(projectPath))
        {
            return false;
        }

        return scope.Contains(PathKey(repositoryRoot, projectPath));
    }

    /// <summary>
    /// The projects of the solution files of a root, as canonical project paths; <c>null</c> when the
    /// root has no solution file and every map below it belongs to the root.
    /// </summary>
    private HashSet<string>? SolutionScope(string repositoryRoot)
    {
        if (string.IsNullOrEmpty(repositoryRoot) || !Directory.Exists(repositoryRoot))
        {
            return null;
        }

        var files = Directory.GetFiles(repositoryRoot, "*.slnx");
        if (files.Length == 0)
        {
            files = Directory.GetFiles(repositoryRoot, "*.sln");
        }

        if (files.Length == 0)
        {
            return null;
        }

        Array.Sort(files, StringComparer.Ordinal);
        var scope = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            if (file.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            {
                AddSlnxProjects(repositoryRoot, text, scope);
            }
            else
            {
                AddSlnProjects(repositoryRoot, text, scope);
            }
        }

        return scope;
    }

    private void AddSlnxProjects(string repositoryRoot, string text, HashSet<string> scope)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(text);
        }
        catch (System.Xml.XmlException)
        {
            return;
        }

        foreach (var element in document.Descendants())
        {
            if (!string.Equals(element.Name.LocalName, "Project", StringComparison.Ordinal))
            {
                continue;
            }

            var path = element.Attribute("Path");
            if (path != null && path.Value.Length > 0)
            {
                scope.Add(PathKey(repositoryRoot, path.Value));
            }
        }
    }

    private void AddSlnProjects(string repositoryRoot, string text, HashSet<string> scope)
    {
        // Project("{type-guid}") = "Name", "relative\path\To.csproj", "{guid}"
        var project = new Regex("^Project\\(\\\"\\{[^}]+\\}\\\"\\)\\s*=\\s*\\\"[^\\\"]*\\\",\\s*\\\"(?<path>[^\\\"]+)\\\"", RegexOptions.CultureInvariant);
        foreach (var raw in text.Split('\n'))
        {
            var match = project.Match(raw.Trim());
            if (match.Success)
            {
                var path = match.Groups["path"].Value;
                if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))
                {
                    scope.Add(PathKey(repositoryRoot, path));
                }
            }
        }
    }

    private string PathKey(string repositoryRoot, string projectPath)
    {
        return _paths.Canonicalize(_paths.ToFull(_paths.Canonicalize(repositoryRoot), projectPath.Replace('\\', '/')));
    }

    private ProjectManifest Manifest(IndexResult result, string generatorVersion, out string symbols, out string files)
    {
        int symbolCount;
        symbols = _ndJson.SerializeAll(result.Symbols, CompareSymbols, out symbolCount);

        int fileCount;
        files = _ndJson.SerializeAll(result.Files, CompareFiles, out fileCount);

        return new ProjectManifest
        {
            SchemaVersion = IMapSchema.SchemaVersion,
            GeneratorVersion = generatorVersion,
            Project = result.Project,
            ProjectPath = result.ProjectPath,
            Framework = result.Framework,
            Role = result.Role,
            Fingerprint = result.Fingerprint,
            Revision = result.Revision,
            Files = fileCount,
            Symbols = symbolCount,
            Di = result.DiFacts.Fingerprint,
            DiEntries = result.DiFacts.Entries
        };
    }

    /// <summary>
    /// Every directory below a root, skipping the ones a version control system and a package manager
    /// own: a map never lives there, and walking them would make the command slow on a large repository.
    /// </summary>
    private IEnumerable<string> EnumerateDirectories(string root, int depth)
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
