using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using AI.Assist.Abstractions;
using AI.Assist.Core;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace AI.Assist.Tasks;

/// <summary>
/// Writes the code map of one project into <c>obj/ai/&lt;Project&gt;</c>. Everything it needs comes
/// from MSBuild item and property values, so the task never guesses a path or a reference.
/// It runs on a normal build and on the design-time builds an IDE performs while a person types, and
/// it skips the work when the inputs of the map have not changed.
/// </summary>
/// <remarks>
/// MSBuild creates a task with its own parameterless constructor and knows nothing of a composition,
/// so the services of the map are taken here, once per execution: one graph per project keeps a cache
/// of one project out of another, and no service of the map is ever reached through a static member.
/// </remarks>
public sealed class IndexTask : Task
{
    [Required]
    public string ProjectName { get; set; } = string.Empty;

    /// <summary>
    /// The target framework of this build, as MSBuild names it. A project built for several frameworks
    /// runs this task once per framework, and each run writes a map of its own.
    /// </summary>
    public string TargetFramework { get; set; } = string.Empty;

    /// <summary>
    /// The full path of the project file. The map stores the path relative to the repository root, and
    /// the task computes it here: an MSBuild function over a property that is not set fails the whole
    /// target with MSB4184, while a path computed in code can always fall back to the project itself.
    /// </summary>
    [Required]
    public string ProjectFullPath { get; set; } = string.Empty;

    /// <summary>
    /// The assembly name of the project. A facts file identifies its owner by the assembly, because
    /// the generator that writes it knows the compilation and not the file name of the project file.
    /// </summary>
    public string AssemblyName { get; set; } = string.Empty;

    /// <summary>
    /// The path the targets published for the facts of a container generator. The task reads exactly
    /// there, so a project that moved its work directory is still read correctly.
    /// </summary>
    public string FactsPath { get; set; } = string.Empty;

    [Required]
    public string RepositoryRoot { get; set; } = string.Empty;

    [Required]
    public string WorkDirectory { get; set; } = string.Empty;

    /// <summary>
    /// The intermediate directory of the project. A file generated there is skipped, because the map
    /// describes the code a person writes, not what the build derives from it.
    /// </summary>
    public string IntermediateDirectory { get; set; } = string.Empty;

    [Required]
    public ITaskItem[] Sources { get; set; } = Array.Empty<ITaskItem>();

    public ITaskItem[] References { get; set; } = Array.Empty<ITaskItem>();

    public ITaskItem[] ProjectReferences { get; set; } = Array.Empty<ITaskItem>();

    public ITaskItem[] ConfigurationFiles { get; set; } = Array.Empty<ITaskItem>();

    public string DefineConstants { get; set; } = string.Empty;

    public string LangVersion { get; set; } = "latest";

    /// <summary>The MSBuild <c>OutputType</c>, so a top-level program is not reported as an error.</summary>
    public string OutputType { get; set; } = "Library";

    public string Revision { get; set; } = string.Empty;

    public string GeneratorVersion { get; set; } = string.Empty;

    /// <summary>src, test, docs or other. Empty means the classifier decides.</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>
    /// True for a design-time build: the IDE asked for a map of code that may not compile yet, so the
    /// compiler errors are not reported as warnings and a partial map is still useful.
    /// </summary>
    public bool DesignTime { get; set; }

    /// <summary>When true the task reports the work it would do and writes nothing.</summary>
    public bool DryRun { get; set; }

    /// <summary>Set when the map was already up to date and nothing was written.</summary>
    [Output]
    public bool UpToDate { get; private set; }

    [Output]
    public ITaskItem[] Diagnostics { get; private set; } = Array.Empty<ITaskItem>();

    [Output]
    public ITaskItem? ManifestPath { get; private set; }

    public override bool Execute()
    {
        try
        {
            var services = new Composition().Services;
            var request = BuildRequest(services);
            if (DryRun)
            {
                Log.LogMessage(MessageImportance.High, "AI.Assist: would index {0} ({1} sources) into {2}", ProjectName, request.SourceFiles.Count, WorkDirectory);
                return true;
            }

            var generatorVersion = ResolveGeneratorVersion(GeneratorVersion);
            ProjectManifest? existing;
            if (services.IndexCache.IsUpToDate(WorkDirectory, request, generatorVersion, out existing))
            {
                UpToDate = true;
                ManifestPath = new TaskItem(Path.Combine(WorkDirectory, IMapSchema.ProjectManifestFileName));
                RemoveStaleMaps(services, request);
                Log.LogMessage(
                    MessageImportance.Low,
                    "AI.Assist: map of {0} is up to date ({1} files, {2} symbols)",
                    ProjectName,
                    existing!.Files,
                    existing.Symbols);
                return true;
            }

            var result = services.ProjectIndexer.Index(request, CancellationToken.None);
            var manifest = services.MapWriter.Write(WorkDirectory, result, generatorVersion);
            RemoveStaleMaps(services, request);

            var items = new List<ITaskItem>();
            foreach (var diagnostic in result.Diagnostics)
            {
                // The map parses and binds the sources without the source generators of the project, so
                // this compilation can be wrong about code a generator writes (a composition root, a
                // serializer). The compiler of the build is authoritative and has already reported every
                // real error and warning, so these are only logged, never turned into warnings of the
                // build; a consumer that needs them reads the Diagnostics output of the task.
                if (!DesignTime)
                {
                    Log.LogMessage(MessageImportance.Low, "AI.Assist: {0}", diagnostic);
                }

                items.Add(new TaskItem(diagnostic));
            }

            Diagnostics = items.ToArray();
            ManifestPath = new TaskItem(Path.Combine(WorkDirectory, IMapSchema.ProjectManifestFileName));

            Log.LogMessage(
                MessageImportance.Low,
                "AI.Assist: {0}: {1} files, {2} symbols, fingerprint {3}{4}",
                ProjectName,
                manifest.Files,
                manifest.Symbols,
                manifest.Fingerprint,
                DesignTime ? " (design-time)" : string.Empty);

            return true;
        }
        catch (IOException exception)
        {
            // A build that runs while another one writes the same directory is not a reason to fail
            // the compilation: the next build of the IDE will write the map.
            Log.LogMessage(MessageImportance.Low, "AI.Assist: {0} skipped, the map is busy: {1}", ProjectName, exception.Message);
            return true;
        }
        catch (UnauthorizedAccessException exception)
        {
            Log.LogMessage(MessageImportance.Low, "AI.Assist: {0} skipped, the map is locked: {1}", ProjectName, exception.Message);
            return true;
        }
        catch (Exception exception)
        {
            Log.LogError("AI.Assist: indexing {0} failed: {1}", ProjectName, exception.Message);
            return false;
        }
    }

    /// <summary>
    /// Removes the map of this project written for another layout of frameworks: a project that
    /// switches between one framework and several writes either <c>obj/ai/&lt;Project&gt;</c> or
    /// <c>obj/ai/&lt;Project&gt;/&lt;framework&gt;</c>. The map of the other layout would stay on disk
    /// and a reader of the work directories, <c>publish</c> among them, would report the same project
    /// twice with declarations that no current build produced. Only the files of a map are removed:
    /// a directory that holds anything else keeps it.
    /// </summary>
    private void RemoveStaleMaps(IServices services, IndexRequest request)
    {
        try
        {
            var work = services.Paths.Canonicalize(WorkDirectory);
            var parent = services.Paths.DirectoryOf(work);
            var nested = !string.IsNullOrEmpty(request.Framework);
            var aiDirectory = nested ? services.Paths.DirectoryOf(parent) : parent;
            var projectDirectory = nested ? parent : work;

            // A work directory outside the documented obj/ai/<Project> layout is left alone: its
            // neighbours and subdirectories belong to whoever placed the map there.
            if (work.Length == 0
                || parent.Length == 0
                || aiDirectory.Length == 0
                || !string.Equals(services.Paths.FileName(aiDirectory), "ai", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(services.Paths.FileName(projectDirectory), services.Paths.Sanitize(request.ProjectName), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!nested)
            {
                foreach (var directory in Directory.GetDirectories(work))
                {
                    RemoveMapFiles(directory);
                }

                return;
            }

            RemoveMapFiles(projectDirectory);
        }
        catch (IOException)
        {
            // Another build is writing the same directory; the next build removes the stale map.
        }
        catch (UnauthorizedAccessException)
        {
            // A locked directory is skipped for the same reason: a stale map never fails a build.
        }
    }

    /// <summary>The version of the map's writer, as the manifest and the generator read it.</summary>
    internal static string ResolveGeneratorVersion(string configured)
    {
        if (!string.IsNullOrEmpty(configured))
        {
            return configured;
        }

        // A consumer never sets AI_AssistGeneratorVersion: MSBuild property functions cannot read a file
        // version, so the targets read the version of the task assembly with GetAssemblyIdentity and
        // this fallback does the same when the task is called without the targets. Without it every
        // consumer map claimed 0.0.0 and an upgrade of the package could not tell a map of another
        // generator from its own.
        var version = typeof(IndexTask).Assembly.GetName().Version;
        return version == null ? "0.0.0" : version.ToString();
    }

    private static void RemoveMapFiles(string directory)
    {
        var names = new[]
        {
            IMapSchema.SymbolsFileName,
            IMapSchema.FilesFileName,
            IMapSchema.ProjectManifestFileName,
            IDiFactsSchema.FileName
        };

        var removed = 0;
        foreach (var name in names)
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path))
            {
                continue;
            }

            File.Delete(path);
            removed++;
        }

        if (removed > 0 && Directory.GetFileSystemEntries(directory).Length == 0)
        {
            Directory.Delete(directory);
        }
    }

    private IndexRequest BuildRequest(IServices services)
    {
        var request = new IndexRequest(services.Paths)
        {
            ProjectName = ProjectName,
            Framework = TargetFramework,
            AssemblyName = AssemblyName,
            FactsPath = FactsPath,
            ProjectPath = ProjectPathOf(services, ProjectFullPath),
            BaseDirectory = RepositoryRoot,
            IntermediateDirectory = IntermediateDirectory,
            LanguageVersion = LangVersion,
            OutputType = OutputType,
            Revision = Revision,
            Role = Role,
            DesignTime = DesignTime
        };

        // The targets never set the role, so a build left it empty and a test project was indexed as a
        // source project: its declarations took the place of a library in the listing of MAP.md and the
        // map never rendered its section for tests.
        request.Role = request.ResolveRole(services.Roles);

        foreach (var source in Sources)
        {
            if (!string.IsNullOrEmpty(source.ItemSpec))
            {
                request.SourceFiles.Add(source.GetMetadata("FullPath"));
            }
        }

        foreach (var reference in References)
        {
            // Only a file reference can be read by Roslyn. A reference without a path is a framework
            // assembly resolved by the compiler itself and is not part of the map.
            var path = reference.GetMetadata("FullPath");
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                request.ReferencePaths.Add(path);
            }
        }

        foreach (var project in ProjectReferences)
        {
            var assemblyName = project.GetMetadata("AssemblyName");
            if (string.IsNullOrEmpty(assemblyName))
            {
                assemblyName = project.GetMetadata("Filename");
            }

            if (!string.IsNullOrEmpty(assemblyName))
            {
                request.ProjectReferenceAssemblies.Add(assemblyName);
            }
        }

        foreach (var file in ConfigurationFiles)
        {
            var path = file.GetMetadata("FullPath");
            if (!string.IsNullOrEmpty(path) && File.Exists(path) && !request.ConfigurationFiles.Contains(path))
            {
                request.ConfigurationFiles.Add(path);
            }
        }

        AddConfigurationFiles(services, request);

        foreach (var define in DefineConstants.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = define.Trim();
            if (trimmed.Length > 0)
            {
                request.PreprocessorSymbols.Add(trimmed);
            }
        }

        return request;
    }

    /// <summary>
    /// The project file relative to the repository root, in the form the map stores. A root that does
    /// not contain the project keeps the full path, so a reader is never shown a relative path that
    /// points at a different file.
    /// </summary>
    private string ProjectPathOf(IServices services, string projectFullPath)
    {
        var project = services.Paths.Canonicalize(projectFullPath);
        if (project.Length == 0)
        {
            return string.Empty;
        }

        return services.Paths.Relative(services.Paths.Canonicalize(RepositoryRoot), project);
    }

    /// <summary>
    /// Adds the files that decide how the sources are read, discovered from the project directory up to
    /// the repository root. The task reads them itself instead of receiving an item list from the
    /// targets: a list filled inside a target is invisible to that target's own up-to-date check, so a
    /// repository that adds a <c>.editorconfig</c> during a session would keep a stale map.
    /// </summary>
    private void AddConfigurationFiles(IServices services, IndexRequest request)
    {
        var root = services.Paths.Canonicalize(RepositoryRoot);
        if (root.Length == 0)
        {
            return;
        }

        var project = services.Paths.ToFull(root, request.ProjectPath);
        var directory = services.Paths.DirectoryOf(project);
        if (directory.Length == 0)
        {
            return;
        }

        foreach (var file in services.FingerprintBuilder.ConfigurationFiles(directory, root))
        {
            var path = file.Replace('/', Path.DirectorySeparatorChar);
            if (!request.ConfigurationFiles.Contains(path))
            {
                request.ConfigurationFiles.Add(path);
            }
        }
    }
}
