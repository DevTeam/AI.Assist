using System;
using System.Collections.Generic;
using System.IO;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Reads the settings of a project from the properties MSBuild passes to the compiler or to the task.
/// A source generator cannot ask MSBuild for a value, so it looks the values up here in one place.
/// </summary>
public interface IMapSettingsReader
{
    /// <summary>Properties the generator has to read from the analyzer config of a compilation.</summary>
    IReadOnlyList<string> PropertyNames { get; }

    /// <summary>
    /// Reads the settings of a project. Returns <c>null</c> when the project does not carry the
    /// targets: the generator and the task live in one assembly, so the generator is loaded into
    /// projects that never asked for a map, and those must compile exactly as before.
    /// </summary>
    MapSettings? TryRead(IReadOnlyDictionary<string, string> properties, string projectPath);
}

/// <summary>The reader of the map settings of a project.</summary>
public sealed class MapSettingsReader : IMapSettingsReader
{
    private readonly IMapPaths _paths;
    private readonly IRoleClassifier _roles;

    public MapSettingsReader(IMapPaths paths, IRoleClassifier roles)
    {
        _paths = paths;
        _roles = roles;
    }

    public IReadOnlyList<string> PropertyNames { get; } = new[]
    {
        "MSBuildProjectName",
        "AI_AssistFramework",
        "AssemblyName",
        "DesignTimeBuild",
        "LangVersion",
        "OutputType",
        "AI_AssistEnabled",
        "AI_AssistProjectPath",
        "AI_AssistDesignTime",
        "AI_AssistRepositoryRoot",
        "AI_AssistWorkDirectory",
        "AI_AssistFactsPath",
        "AI_AssistIntermediateDirectory",
        "AI_AssistProjectRole",
        "AI_AssistGeneratorVersion",
        "AI_AssistRevision",
        "AI_AssistConfigurationFiles",
        "AI_AssistProjectReferences"
    };

    public MapSettings? TryRead(IReadOnlyDictionary<string, string> properties, string projectPath)
    {
        if (properties == null)
        {
            throw new ArgumentNullException(nameof(properties));
        }

        var projectFullPath = _paths.Canonicalize(projectPath);
        var projectDirectory = _paths.DirectoryOf(projectFullPath);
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
            projectName = _paths.Stem(projectFullPath);
        }

        var workDirectory = PathOf(properties, "AI_AssistWorkDirectory", projectDirectory);
        if (workDirectory.Length == 0)
        {
            workDirectory = _paths.Canonicalize(Path.Combine(
                projectDirectory,
                IMapSchema.WorkDirectory.Replace('/', Path.DirectorySeparatorChar),
                _paths.Sanitize(projectName!)));
        }

        var role = Value(properties, "AI_AssistProjectRole");
        if (string.IsNullOrEmpty(role))
        {
            // The targets of this package never set the role, so the value is normally absent and a
            // test project would reach the map as a source one: its declarations would take space in
            // the listing of types and the map would have no section for tests at all. The rule lives
            // in the classifier, which is the object the file cards already ask.
            role = _roles.IsTestProject(projectFullPath, projectName!) ? IMapRoles.Test : IMapRoles.Source;
        }

        return new MapSettings(_paths)
        {
            ProjectPath = projectFullPath,
            ProjectName = projectName!,
            Framework = Value(properties, "AI_AssistFramework") ?? string.Empty,
            AssemblyName = Value(properties, "AssemblyName") ?? string.Empty,
            FactsPath = PathOf(properties, "AI_AssistFactsPath", projectDirectory),
            RepositoryRoot = repositoryRoot,
            WorkDirectory = workDirectory,
            IntermediateDirectory = PathOf(properties, "AI_AssistIntermediateDirectory", projectDirectory),
            Role = role!,
            GeneratorVersion = Value(properties, "AI_AssistGeneratorVersion") ?? "0.0.0",
            Revision = Value(properties, "AI_AssistRevision") ?? string.Empty,
            LanguageVersion = Value(properties, "LangVersion") ?? "latest",
            OutputType = Value(properties, "OutputType") ?? "Library",
            ConfigurationFiles = Value(properties, "AI_AssistConfigurationFiles") ?? string.Empty,
            ProjectReferences = Value(properties, "AI_AssistProjectReferences") ?? string.Empty,
            DesignTime = Flag(properties, "DesignTimeBuild") || Flag(properties, "AI_AssistDesignTime")
        };
    }

    private string? Value(IReadOnlyDictionary<string, string> properties, string name)
    {
        string value;
        return properties.TryGetValue(name, out value) && !string.IsNullOrEmpty(value) ? value : null;
    }

    private bool Flag(IReadOnlyDictionary<string, string> properties, string name)
    {
        var value = Value(properties, name);
        bool parsed;
        return value != null && bool.TryParse(value, out parsed) && parsed;
    }

    private string PathOf(IReadOnlyDictionary<string, string> properties, string name, string projectDirectory)
    {
        var value = Value(properties, name);
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : _paths.Canonicalize(_paths.ToFull(projectDirectory, value!));
    }
}
