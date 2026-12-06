using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// What a project tells the map about itself: its identity, where the map lands and how the code is
/// read. The MSBuild task receives these values as task parameters; the source generator receives the
/// same ones as <c>build_property.*</c> analyzer config options and passes them as a dictionary. One
/// class then serves both, so the two paths cannot drift apart.
/// </summary>
public sealed class MapSettings
{
    /// <summary>Properties the generator has to read from the analyzer config of a compilation.</summary>
    public static readonly string[] PropertyNames =
    {
        "MSBuildProjectName",
        "DesignTimeBuild",
        "LangVersion",
        "OutputType",
        "AI_AssistEnabled",
        "AI_AssistProjectPath",
        "AI_AssistDesignTime",
        "AI_AssistRepositoryRoot",
        "AI_AssistWorkDirectory",
        "AI_AssistIntermediateDirectory",
        "AI_AssistProjectRole",
        "AI_AssistGeneratorVersion",
        "AI_AssistRevision",
        "AI_AssistConfigurationFiles",
        "AI_AssistProjectReferences"
    };

    /// <summary>
    /// Reads the settings of a project. Returns <c>null</c> when the project does not carry the
    /// targets: the generator and the task live in one assembly, so the generator is loaded into
    /// projects that never asked for a map, and those must compile exactly as before.
    /// </summary>
    public static MapSettings? TryRead(IReadOnlyDictionary<string, string> properties, string projectPath)
    {
        if (properties == null)
        {
            throw new ArgumentNullException(nameof(properties));
        }

        var projectFullPath = MapPaths.Canonicalize(projectPath);
        var projectDirectory = MapPaths.DirectoryOf(projectFullPath);
        if (projectDirectory.Length == 0)
        {
            return null;
        }

        var repositoryRoot = PathOf(properties, "AI_AssistRepositoryRoot", projectDirectory);
        if (repositoryRoot.Length == 0)
        {
            // The targets always pass the root. Without it the map has no coordinate system, and a
            // path relative to a guessed root would be wrong in a way a reader could not detect.
            return null;
        }

        var projectName = Value(properties, "MSBuildProjectName");
        if (string.IsNullOrEmpty(projectName))
        {
            projectName = MapPaths.Stem(projectFullPath);
        }

        var workDirectory = PathOf(properties, "AI_AssistWorkDirectory", projectDirectory);
        if (workDirectory.Length == 0)
        {
            workDirectory = MapPaths.Canonicalize(Path.Combine(projectDirectory, MapSchema.WorkDirectory.Replace('/', Path.DirectorySeparatorChar), MapPaths.Sanitize(projectName!)));
        }

        var role = Value(properties, "AI_AssistProjectRole");
        return new MapSettings
        {
            ProjectPath = projectFullPath,
            ProjectName = projectName!,
            RepositoryRoot = repositoryRoot,
            WorkDirectory = workDirectory,
            IntermediateDirectory = PathOf(properties, "AI_AssistIntermediateDirectory", projectDirectory),
            Role = string.IsNullOrEmpty(role) ? MapRoles.Source : role!,
            GeneratorVersion = Value(properties, "AI_AssistGeneratorVersion") ?? CompilationIndexer.DefaultGeneratorVersion,
            Revision = Value(properties, "AI_AssistRevision") ?? string.Empty,
            LanguageVersion = Value(properties, "LangVersion") ?? "latest",
            OutputType = Value(properties, "OutputType") ?? "Library",
            ConfigurationFiles = Value(properties, "AI_AssistConfigurationFiles") ?? string.Empty,
            ProjectReferences = Value(properties, "AI_AssistProjectReferences") ?? string.Empty,
            DesignTime = Flag(properties, "DesignTimeBuild") || Flag(properties, "AI_AssistDesignTime")
        };
    }

    /// <summary>Absolute path of the project file.</summary>
    public string ProjectPath { get; set; } = string.Empty;

    public string ProjectName { get; set; } = string.Empty;

    public string RepositoryRoot { get; set; } = string.Empty;

    /// <summary>Absolute path of the directory the map of this project lands in.</summary>
    public string WorkDirectory { get; set; } = string.Empty;

    public string IntermediateDirectory { get; set; } = string.Empty;

    public string Role { get; set; } = MapRoles.Source;

    public string GeneratorVersion { get; set; } = CompilationIndexer.DefaultGeneratorVersion;

    public string Revision { get; set; } = string.Empty;

    public string LanguageVersion { get; set; } = "latest";

    public string OutputType { get; set; } = "Library";

    /// <summary>Absolute configuration file paths separated by <c>;</c>.</summary>
    public string ConfigurationFiles { get; set; } = string.Empty;

    /// <summary>Assembly names of the project references separated by <c>;</c>.</summary>
    public string ProjectReferences { get; set; } = string.Empty;

    /// <summary>True when the compilation is the design-time build of an editor.</summary>
    public bool DesignTime { get; set; }

    /// <summary>Project path relative to the repository root, with forward slashes.</summary>
    public string RelativeProjectPath => MapPaths.Relative(RepositoryRoot, ProjectPath);

    /// <summary>The request an extraction needs, filled from these settings.</summary>
    public IndexRequest ToRequest()
    {
        var request = new IndexRequest
        {
            ProjectName = ProjectName,
            ProjectPath = RelativeProjectPath,
            BaseDirectory = RepositoryRoot,
            IntermediateDirectory = IntermediateDirectory,
            LanguageVersion = LanguageVersion,
            OutputType = OutputType,
            Revision = Revision,
            GeneratorVersion = GeneratorVersion,
            Role = Role,
            DesignTime = DesignTime
        };

        foreach (var file in Split(ConfigurationFiles))
        {
            if (File.Exists(file) && !request.ConfigurationFiles.Contains(file))
            {
                request.ConfigurationFiles.Add(file);
            }
        }

        foreach (var name in Split(ProjectReferences))
        {
            if (!request.ProjectReferenceAssemblies.Contains(name))
            {
                request.ProjectReferenceAssemblies.Add(name);
            }
        }

        return request;
    }

    private static string? Value(IReadOnlyDictionary<string, string> properties, string name)
    {
        string value;
        return properties.TryGetValue(name, out value) && !string.IsNullOrEmpty(value) ? value : null;
    }

    private static bool Flag(IReadOnlyDictionary<string, string> properties, string name)
    {
        var value = Value(properties, name);
        bool parsed;
        return value != null && bool.TryParse(value, out parsed) && parsed;
    }

    private static string PathOf(IReadOnlyDictionary<string, string> properties, string name, string projectDirectory)
    {
        var value = Value(properties, name);
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : MapPaths.Canonicalize(MapPaths.ToFull(projectDirectory, value!));
    }

    private static List<string> Split(string value)
    {
        var result = new List<string>();
        foreach (var part in value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0)
            {
                result.Add(trimmed);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    public override string ToString() =>
        string.Format(CultureInfo.InvariantCulture, "{0} ({1}, design-time: {2})", ProjectName, Role, DesignTime);
}
