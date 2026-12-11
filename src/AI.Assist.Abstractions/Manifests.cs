using System;

namespace AI.Assist.Abstractions;

/// <summary>What a project build wrote into its work directory.</summary>
public sealed class ProjectManifest
{
    public int SchemaVersion { get; set; } = IMapSchema.SchemaVersion;

    public string GeneratorVersion { get; set; } = string.Empty;

    public string Project { get; set; } = string.Empty;

    /// <summary>Project file path relative to the solution root, forward slashes.</summary>
    public string ProjectPath { get; set; } = string.Empty;

    public string Role { get; set; } = IMapRoles.Source;

    /// <summary>SHA256 over sources, references, options and configuration files.</summary>
    public string Fingerprint { get; set; } = string.Empty;

    public string Revision { get; set; } = string.Empty;

    public int Files { get; set; }

    public int Symbols { get; set; }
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
}
