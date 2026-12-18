using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Mcp;

/// <summary>
/// A session that holds the compilation of the projects it was asked about, so a question about one
/// declaration does not pay for the whole repository and a second question pays nothing at all.
/// </summary>
public interface IWorkspaceSession
{
    /// <summary>The directory this session serves, as it was resolved from the request of the client.</summary>
    string Root { get; }

    /// <summary>
    /// Loads the compilation of one project, or of every project the directory holds when the name is
    /// empty, and reports how many declarations each of them binds.
    /// </summary>
    SessionLoadResult Load(string? project, System.Threading.CancellationToken cancellationToken);

    /// <summary>The compilation of a project this session holds, or <c>null</c> when it holds none.</summary>
    LoadedProject? Find(string project);

    /// <summary>Every project of the directory, whether or not its compilation is loaded.</summary>
    IReadOnlyList<string> Projects { get; }
}

/// <summary>What one load produced: the projects it reached and why it stopped at the map when it did.</summary>
public sealed class SessionLoadResult
{
    public string Root { get; set; } = string.Empty;

    /// <summary>The level the answer was obtained at: <c>compilation</c> once a project binds.</summary>
    public string Tier { get; set; } = SessionTiers.Map;

    /// <summary>Why a level above the map was not reached, or an empty string when it was.</summary>
    public string Reason { get; set; } = string.Empty;

    public List<LoadedProject> Projects { get; } = new List<LoadedProject>();
}

/// <summary>One project of a session: its identity, its compilation and what that compilation binds.</summary>
public sealed class LoadedProject
{
    public string Project { get; set; } = string.Empty;

    public string ProjectPath { get; set; } = string.Empty;

    public string AssemblyName { get; set; } = string.Empty;

    public string TargetFramework { get; set; } = string.Empty;

    /// <summary>True when the compilation of this project was built and binds its references.</summary>
    public bool Loaded { get; set; }

    /// <summary>A declaration count of the compilation, which is what the map would have counted too.</summary>
    public int Declarations { get; set; }

    /// <summary>Why this project did not load, or an empty string.</summary>
    public string Error { get; set; } = string.Empty;

    /// <summary>
    /// The compilation, or <c>null</c> when the project did not load. It is never serialized: a
    /// compilation is a graph of compiler objects, and an answer to a client holds what it binds.
    /// </summary>
    [JsonIgnore]
    public CSharpCompilation? Compilation { get; set; }
}
