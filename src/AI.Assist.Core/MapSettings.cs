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
    private readonly IMapPaths _paths;

    public MapSettings(IMapPaths paths)
    {
        _paths = paths;
    }

    /// <summary>Absolute path of the project file.</summary>
    public string ProjectPath { get; set; } = string.Empty;

    public string ProjectName { get; set; } = string.Empty;

    /// <summary>
    /// The target framework of the compilation, as MSBuild names it. Empty when the project targets
    /// one framework that the build did not name.
    /// </summary>
    public string Framework { get; set; } = string.Empty;

    /// <summary>
    /// The assembly name of the project. A facts file identifies its owner by the assembly, because a
    /// generator knows the compilation and not the file name of the project file, and the two differ
    /// whenever a project sets <c>AssemblyName</c>.
    /// </summary>
    public string AssemblyName { get; set; } = string.Empty;

    /// <summary>
    /// The path the build published for the facts of a container generator, absolute. A generator
    /// outside this package writes there, and its own generator cannot compute that path: the value
    /// comes from the targets of the map.
    /// </summary>
    public string FactsPath { get; set; } = string.Empty;

    public string RepositoryRoot { get; set; } = string.Empty;

    /// <summary>Absolute path of the directory the map of this project lands in.</summary>
    public string WorkDirectory { get; set; } = string.Empty;

    public string IntermediateDirectory { get; set; } = string.Empty;

    public string Role { get; set; } = IMapRoles.Source;

    public string GeneratorVersion { get; set; } = "0.0.0";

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
    public string RelativeProjectPath => _paths.Relative(RepositoryRoot, ProjectPath);

    /// <summary>The request an extraction needs, filled from these settings.</summary>
    public IndexRequest ToRequest()
    {
        var request = new IndexRequest(_paths)
        {
            ProjectName = ProjectName,
            Framework = Framework,
            AssemblyName = AssemblyName,
            FactsPath = FactsPath,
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

    private List<string> Split(string value)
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
