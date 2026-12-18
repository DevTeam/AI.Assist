using System;

namespace AI.Assist.Abstractions;

/// <summary>What a project build wrote into its work directory.</summary>
public sealed class ProjectManifest
{
    public int SchemaVersion { get; set; } = IMapSchema.SchemaVersion;

    public string GeneratorVersion { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    /// <summary>
    /// Project file path relative to the solution root, forward slashes.
    /// </summary>
    public string ProjectPath { get; set; } = string.Empty;

    /// <summary>
    /// The target framework this map describes, or an empty string for a project that targets one
    /// framework without naming it. A project built for several frameworks compiles one map per
    /// framework, so the name of a project alone no longer identifies a map.
    /// </summary>
    public string Framework { get; set; } = string.Empty;

    public string Role { get; set; } = IMapRoles.Source;

    /// <summary>SHA256 over sources, references, options and configuration files.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public string Revision { get; set; } = string.Empty;

    public int Files { get; set; }

    public int Symbols { get; set; }

    /// <summary>
    /// The fingerprint of the facts a container generator reported, or an empty string when the project
    /// has none. A snapshot keeps it next to its copy of the facts, so a reader can tell whether the
    /// two describe the same build.
    /// </summary>
    public string Di { get; set; } = string.Empty;

    /// <summary>The number of facts records: setups, roots, bindings, edges and diagnostics.</summary>
    public int DiEntries { get; set; }
}

/// <summary>What <c>ai-assist publish</c> wrote into the snapshot directory.</summary>
public sealed class SolutionManifest
{
    public int SchemaVersion { get; set; } = IMapSchema.SchemaVersion;

    public string GeneratorVersion { get; set; } = string.Empty;

    public string Revision { get; set; } = string.Empty;

    public string Fingerprint { get; set; } = string.Empty;

    public ProjectManifest[] Projects { get; set; } = Array.Empty<ProjectManifest>();

    public int MapChars { get; set; }

    public int MapEntries { get; set; }

    public string[] SymbolFiles { get; set; } = Array.Empty<string>();

    /// <summary>The facts of every project that has them, as paths inside the snapshot.</summary>
    public string[] DiFiles { get; set; } = Array.Empty<string>();
}
