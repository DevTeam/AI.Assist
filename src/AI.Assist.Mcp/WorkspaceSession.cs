using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Mcp;

/// <summary>
/// A session over the projects of one directory. Nothing is compiled until a request needs it: a
/// question about the repository as a whole is answered from the map, and only a question about
/// declarations pays for a compilation, one project at a time.
/// </summary>
/// <remarks>
/// The composition that holds this object is shared by every request of the server, so the cache is
/// guarded here and not by a hint of the container: the lifetime of a session outlives a request, and
/// two clients may ask at once.
/// </remarks>
public sealed class WorkspaceSession : IWorkspaceSession
{
    private static readonly string[] IgnoredSegments = ["obj", "bin", "artifacts", "node_modules", ".git", ".vs", ".idea"];

    private readonly IServices _services;
    private readonly IProjectQuery _query;
    private readonly object _gate = new();
    private readonly Dictionary<string, LoadedProject> _loaded = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<string>? _projects;

    private int _generation;

    public WorkspaceSession(string root, IServices services, IProjectQuery query, bool mapFallback = true)
    {
        _services = services;
        _query = query;
        MapFallback = mapFallback;
        Root = _services.Paths.Canonicalize(root);
    }

    public string Root { get; }

    /// <summary>
    /// True when a question the loaded compilations cannot answer may be answered from the map of the last
    /// build. The server decides it once, on the command line, and every answer of this session obeys it.
    /// </summary>
    public bool MapFallback { get; }

    /// <summary>
    /// The number of the generation of this session. A load changes what the session holds, so it goes
    /// up by one; an answer produced from a generation says which one, and a caller that remembers the
    /// number knows whether a second answer describes the same code.
    /// </summary>
    public int Generation
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    /// <summary>Every project file of the directory, in ordinal order of its path.</summary>
    public IReadOnlyList<string> Projects
    {
        get
        {
            lock (_gate)
            {
                return _projects ??= FindProjects();
            }
        }
    }

    public LoadedProject? Find(string project)
    {
        lock (_gate)
        {
            LoadedProject result;
            return _loaded.TryGetValue(project, out result!) ? result : null;
        }
    }

    /// <summary>
    /// The projects this session compiled, without the duplicates the cache holds for the same object:
    /// a project is reachable by its path and by its assembly name, and a query wants it once.
    /// </summary>
    public IReadOnlyList<LoadedProject> LoadedProjects
    {
        get
        {
            lock (_gate)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var result = new List<LoadedProject>();
                foreach (var project in _loaded.Values)
                {
                    if (project.Loaded && seen.Add(project.ProjectPath))
                    {
                        result.Add(project);
                    }
                }

                result.Sort((left, right) => string.CompareOrdinal(left.ProjectPath, right.ProjectPath));
                return result;
            }
        }
    }

    public SessionLoadResult Load(string? project, CancellationToken cancellationToken, bool forceReload = false)
    {
        var result = new SessionLoadResult { Root = Root };
        lock (_gate)
        {
            _projects = null;
        }
        var targets = Targets(project);

        if (targets.Count == 0)
        {
            result.Reason = project is { Length: > 0 }
                ? "No project named '" + project + "' was found under " + Root + "."
                : "No project file was found under " + Root + ".";
            return Stamped(result);
        }

        var invalid = LoadedProjects.Where(item => item.IsStale() || forceReload && targets.Contains(item.ProjectPath, StringComparer.OrdinalIgnoreCase))
            .Select(item => item.ProjectPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (invalid.Count > 0)
        {
            var cached = LoadedProjects;
            int previous;
            do
            {
                previous = invalid.Count;
                foreach (var item in cached)
                    if (item.ProjectReferencePaths.Any(path => invalid.Contains(Path.GetFullPath(path)))) invalid.Add(item.ProjectPath);
            } while (invalid.Count > previous);
            foreach (var item in invalid)
                if (Projects.Contains(item) && !targets.Contains(item)) targets.Add(item);
            Invalidate(invalid);
        }
        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Projects.Add(LoadProject(target, cancellationToken));
        }

        var loaded = result.Projects.Count(item => item.Loaded);
        if (loaded > 0)
        {
            result.Tier = SessionTiers.Compilation;
        }
        else
        {
            // A session that could not compile says why in a sentence a caller can act on, and the
            // first project's message is the one that matters: the others usually failed the same way.
            result.Reason = result.Projects.Count > 0 ? result.Projects[0].Error : string.Empty;

            // A server started with --no-map-fallback refuses instead of naming a level it did not reach.
            if (!MapFallback)
            {
                result.Tier = SessionTiers.Refused;
                result.Reason += " This server was started with --no-map-fallback, so it refuses instead of "
                                 + "describing the map of the last build.";
            }
        }

        return Stamped(result);
    }

    /// <summary>
    /// Stamps an answer of a load with the generation of the session and whether any compilation it
    /// holds moved on. Every answer of the server carries the provenance, and a load is an answer too.
    /// </summary>
    private SessionLoadResult Stamped(SessionLoadResult result)
    {
        result.Generation = Generation;
        lock (_gate)
        {
            foreach (var project in _loaded.Values)
            {
                if (project.Loaded && project.IsStale())
                {
                    result.Stale = true;
                    break;
                }
            }
        }

        return result;
    }

    // Refresh known documents and their consumers without executing project targets.
    // Changes to the input set or build settings require an explicitly approved session_load.
    public void RefreshSources()
    {
        lock (_gate)
        {
            var projects = LoadedProjects;
            var replacements = new Dictionary<Compilation, Compilation>();
            var updated = new List<LoadedProject>();
            var pending = new List<LoadedProject>(projects);
            while (pending.Count > 0)
            {
                var project = pending.FirstOrDefault(p => !p.Compilation!.References.OfType<CompilationReference>()
                    .Any(r => pending.Any(candidate => candidate.Compilation == r.Compilation)));
                if (project == null) return;
                pending.Remove(project);
                var original = project.Compilation!;
                var compilation = original;
                var stamps = new Dictionary<string, FileStamp>(project.Stamps, project.Stamps.Comparer);
                foreach (var tree in original.SyntaxTrees)
                {
                    if (!stamps.TryGetValue(tree.FilePath, out var old)) continue;
                    var current = FileStamp.Of(tree.FilePath);
                    if (current == null || current.Value.Equals(old)) continue;
                    var text = Microsoft.CodeAnalysis.Text.SourceText.From(File.ReadAllText(tree.FilePath), tree.Encoding);
                    if (!current.Equals(FileStamp.Of(tree.FilePath))) return;
                    compilation = compilation.ReplaceSyntaxTree(tree, tree.WithChangedText(text));
                    stamps[tree.FilePath] = current.Value;
                }
                foreach (var reference in original.References.OfType<CompilationReference>())
                {
                    if (replacements.TryGetValue(reference.Compilation, out var replacement))
                        compilation = compilation.ReplaceReference(reference, replacement.ToMetadataReference(
                            reference.Properties.Aliases, reference.Properties.EmbedInteropTypes));
                }
                if (original == compilation) continue;
                if (project.InventoryChanged || project.Stamps.Any(pair => !pair.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    && !pair.Value.Equals(FileStamp.Of(pair.Key)))) return;
                replacements.Add(original, compilation);
                var copy = new LoadedProject
                {
                    ProjectPath = project.ProjectPath, Project = project.Project, AssemblyName = project.AssemblyName,
                    TargetFramework = project.TargetFramework, Compilation = compilation, Request = project.Request,
                    Loaded = true, Declarations = CountDeclarations(compilation, CancellationToken.None)
                };
                copy.ProjectReferencePaths.AddRange(project.ProjectReferencePaths);
                copy.CaptureInputs();
                foreach (var pair in stamps) copy.Stamps[pair.Key] = pair.Value;
                updated.Add(copy);
            }
            if (updated.Count > 0) _generation++;
            foreach (var project in updated)
            {
                project.Generation = _generation;
                _loaded[_services.Paths.Canonicalize(project.ProjectPath)] = project;
                if (project.AssemblyName.Length > 0) _loaded[project.AssemblyName] = project;
            }
        }
    }

    public SessionLoadResult Refresh(IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var generation = Generation;
        RefreshSources();
        var result = new SessionLoadResult { Root = Root, Tier = SessionTiers.Compilation };
        result.Projects.AddRange(LoadedProjects.Where(project => project.Generation > generation));
        if (result.Projects.Count == 0)
            result.Reason = "No loaded source was refreshed. Call session_load to check project inputs.";
        return Stamped(result);
    }

    /// <summary>
    /// The projects a load names: one by its name or file name, or all of them. A client that asks for
    /// the whole directory gets every project, which is the expensive but complete answer.
    /// </summary>
    private List<string> Targets(string? project)
    {
        var all = Projects;
        if (string.IsNullOrWhiteSpace(project))
        {
            return new List<string>(all);
        }

        var name = project.Trim();
        if (Path.GetExtension(name).ToLowerInvariant() is ".sln" or ".slnx")
        {
            var solution = Path.GetFullPath(name, Root);
            var relative = Path.GetRelativePath(Root, solution);
            if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal) || !File.Exists(solution))
                return new List<string>();
            for (var path = solution; path != null && path != Root; path = Path.GetDirectoryName(path))
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return new List<string>();
            var entries = name.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
                ? System.Xml.Linq.XDocument.Load(solution).Descendants("Project").Select(item => (string?)item.Attribute("Path"))
                : File.ReadLines(solution).Where(line => line.StartsWith("Project(", StringComparison.Ordinal))
                    .Select(line => line.Split('"').ElementAtOrDefault(5));
            var paths = entries.OfType<string>().Where(item => item.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .Select(item => _services.Paths.Canonicalize(Path.GetFullPath(item.Replace((char)92, '/'), Path.GetDirectoryName(solution)!)))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return all.Where(path => paths.Contains(_services.Paths.Canonicalize(path))).ToList();
        }
        var matches = new List<string>();
        foreach (var path in all)
        {
            var file = Path.GetFileNameWithoutExtension(path);
            if (string.Equals(file, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, name, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(path);
            }
        }

        if (matches.Count == 0)
        {
            // A client may name a declaration or a path of the project, so a suffix of the path is
            // tried before the project is called unknown.
            foreach (var path in all)
            {
                if (path.EndsWith(Path.DirectorySeparatorChar + name + ".csproj", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith("/" + name + ".csproj", StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(path);
                }
            }
        }

        return matches;
    }

    private void Invalidate(HashSet<string> targets)
    {
        lock (_gate)
        {
            foreach (var key in _loaded.Where(pair => targets.Contains(pair.Value.ProjectPath) || targets.Contains(_services.Paths.Canonicalize(pair.Value.ProjectPath))).Select(pair => pair.Key).ToArray())
                _loaded.Remove(key);
        }
    }

    private LoadedProject LoadProject(string projectPath, CancellationToken cancellationToken)
    {
        var key = _services.Paths.Canonicalize(projectPath);

        // A second request about the same project costs nothing, unless a source file changed since it
        // was compiled: then the cache describes code that is no longer on disk, and the only way out of
        // a stale answer is to compile the project again. Without this a session could report that its
        // code moved on and still have no call that would refresh it.
        lock (_gate)
        {
            LoadedProject cached;
            if (_loaded.TryGetValue(key, out cached!) && cached.Loaded && !cached.IsStale())
            {
                return cached;
            }
        }

        var loaded = Compile(projectPath, cancellationToken);

        lock (_gate)
        {
            _generation++;
            loaded.Generation = _generation;
            _loaded[key] = loaded;

            // The assembly name is what a project reference points at, so the same project is also
            // found by it: a caller asks by the name it sees in a dependency edge.
            if (loaded.AssemblyName.Length > 0)
            {
                _loaded[loaded.AssemblyName] = loaded;
            }
        }

        return loaded;
    }

    private LoadedProject Compile(string projectPath, CancellationToken cancellationToken)
    {
        var answer = _query.Query(projectPath, cancellationToken);
        var project = new LoadedProject
        {
            ProjectPath = answer.ProjectPath,
            AssemblyName = answer.AssemblyName,
            TargetFramework = answer.TargetFramework,
            Project = string.IsNullOrEmpty(answer.AssemblyName)
                ? Path.GetFileNameWithoutExtension(projectPath)
                : answer.AssemblyName
        };

        if (!answer.Succeeded)
        {
            project.Error = answer.Error.Length > 0
                ? answer.Error
                : "The build of " + Path.GetFileName(projectPath) + " reported no source file.";
            return project;
        }

        var request = new IndexRequest(_services.Paths)
        {
            ProjectName = project.Project,
            AssemblyName = answer.AssemblyName,
            ProjectPath = _services.Paths.Relative(Root, projectPath),
            Framework = answer.TargetFramework,
            BaseDirectory = Root,
            IntermediateDirectory = answer.IntermediateDirectory,
            LanguageVersion = answer.LangVersion,
            OutputType = answer.OutputType,
            Role = _services.Roles.IsTestProject(_services.Paths.Relative(Root, projectPath), project.Project)
                ? IMapRoles.Test
                : IMapRoles.Source,

            // The query asks a design-time build, so the code it describes may be half-written and its
            // errors are not defects of the code.
            DesignTime = true
        };

        foreach (var file in answer.CompileFiles)
        {
            request.SourceFiles.Add(file);
        }

        foreach (var reference in answer.References)
        {
            request.ReferencePaths.Add(reference.Path);
            if (reference.ProjectFile.Length > 0)
            {
                request.ProjectReferenceAssemblies.Add(Path.GetFileNameWithoutExtension(reference.ProjectFile));
                project.ProjectReferencePaths.Add(_services.Paths.Canonicalize(reference.ProjectFile));
            }
        }

        foreach (var symbol in answer.DefineConstants)
        {
            request.PreprocessorSymbols.Add(symbol);
        }

        try
        {
            var compilation = _services.Compiler.Compile(request, cancellationToken);
            var options = compilation.Options;
            var diagnostics = options.SpecificDiagnosticOptions;
            foreach (var code in answer.NoWarn.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
            {
                var id = int.TryParse(code, out var number) ? "CS" + number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) : code;
                diagnostics = diagnostics.SetItem(id, ReportDiagnostic.Suppress);
            }
            options = options.WithSpecificDiagnosticOptions(diagnostics);
            if (Enum.TryParse<NullableContextOptions>(answer.Nullable, true, out var nullable))
                options = options.WithNullableContextOptions(nullable);
            compilation = WithProjectReferences(compilation.WithOptions(options), answer, cancellationToken);
            project.Compilation = compilation;
            project.Request = request;
            project.Declarations = CountDeclarations(compilation, cancellationToken);
            project.CaptureInputs();
            project.Loaded = true;

            // The compilation is a statement about the files as they were at this moment. Recording
            // their state is what lets a later answer tell the caller the code has moved on, instead of
            // silently describing a file that no longer exists in that form.
            foreach (var file in request.SourceFiles)
            {
                var stamp = FileStamp.Of(file);
                if (stamp != null)
                {
                    project.Stamps[file] = stamp.Value;
                }
            }
        }
        catch (Exception exception) when (exception is IOException || exception is InvalidOperationException)
        {
            project.Error = "The compilation of " + project.Project + " failed: " + exception.Message;
        }

        return project;
    }

    /// <summary>
    /// Replaces the assembly of a project reference with the compilation this session holds, and adds
    /// one when the build produced no assembly for it. A design-time build does not run the compiler, so
    /// the assembly of a referenced project may not exist at all: the reference is then missing from the
    /// compilation, and a session that only replaced an existing one would report the names of that
    /// project as undeclared. The compilation of the referenced project is the code that is open in
    /// front of the person, and it is the right reference either way.
    /// </summary>
    /// <remarks>
    /// A metadata reference made from a compilation carries that compilation and not the references it
    /// was built against, so the references of the referenced project are added as well. Without them a
    /// project two steps down the graph loses the names of the project at the top of it, and every such
    /// use of a declaration is silently missing from an answer.
    /// </remarks>
    private CSharpCompilation WithProjectReferences(
        CSharpCompilation compilation,
        ProjectQueryResult answer,
        CancellationToken cancellationToken)
    {
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var projectFiles = new List<string>();
        foreach (var reference in answer.References)
        {
            if (reference.ProjectFile.Length > 0 && File.Exists(reference.ProjectFile))
            {
                projectFiles.Add(reference.ProjectFile);
            }
        }

        return WithProjectReferences(compilation, projectFiles, added, cancellationToken);
    }

    /// <summary>Adds the compilations of a set of projects, and of everything they reference, in order.</summary>
    private CSharpCompilation WithProjectReferences(
        CSharpCompilation compilation,
        List<string> projectFiles,
        HashSet<string> added,
        CancellationToken cancellationToken)
    {
        foreach (var projectFile in projectFiles)
        {
            var key = _services.Paths.Canonicalize(projectFile);
            if (!added.Add(key))
            {
                continue;
            }

            var loaded = LoadProject(projectFile, cancellationToken);
            if (loaded.Compilation == null)
            {
                continue;
            }

            var assemblyName = loaded.Compilation.AssemblyName;
            MetadataReference? existing = null;
            if (assemblyName != null)
            {
                foreach (var candidate in compilation.References)
                {
                    if (candidate is CompilationReference)
                    {
                        continue;
                    }

                    // The reference a build reported is a file and the one this session adds is an
                    // assembly name, so both spellings of one assembly have to be recognised: a second
                    // reference to one assembly is not a duplicate use, it is a build that fails.
                    var display = candidate.Display ?? string.Empty;
                    var byName = string.Equals(display, assemblyName, StringComparison.OrdinalIgnoreCase);
                    var byFile = string.Equals(
                        Path.GetFileNameWithoutExtension(display),
                        assemblyName,
                        StringComparison.OrdinalIgnoreCase);

                    if (byName || byFile)
                    {
                        existing = candidate;
                        break;
                    }
                }
            }

            var replacement = loaded.Compilation.ToMetadataReference();
            compilation = existing != null
                ? compilation.ReplaceReference(existing, replacement)
                : compilation.AddReferences(replacement);

            compilation = WithProjectReferences(compilation, loaded.ProjectReferencePaths, added, cancellationToken);
        }

        return compilation;
    }

    /// <summary>
    /// The number of declarations a compilation binds, counted the way the map counts them: one per
    /// file, with the accessibility rule the extraction applies. A count from the map instead would
    /// describe the last build and not the compilation this session holds.
    /// </summary>
    private int CountDeclarations(CSharpCompilation compilation, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var tree in compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            count += _services.CompilationIndexer.DeclarationIds(compilation, tree, cancellationToken).Count;
        }

        return count;
    }

    private IReadOnlyList<string> FindProjects()
    {
        var result = new List<string>();
        if (!Directory.Exists(Root))
        {
            return result;
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
        foreach (var path in Directory.EnumerateFiles(Root, "*.csproj", options))
        {
            if (IsIgnored(path))
            {
                continue;
            }

            result.Add(path);
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    private bool IsIgnored(string path)
    {
        var relative = _services.Paths.Relative(Root, path);
        foreach (var segment in relative.Split('/'))
        {
            foreach (var ignored in IgnoredSegments)
            {
                if (string.Equals(ignored, segment, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
