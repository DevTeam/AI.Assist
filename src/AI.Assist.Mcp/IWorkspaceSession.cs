using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using AI.Assist.Core;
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
    /// True when a question the loaded compilations cannot answer may be answered from the map of the last
    /// build. It is the decision of the person who started the server and never a setting of a request.
    /// </summary>
    bool MapFallback { get; }

    /// <summary>
    /// Loads the compilation of one project, or of every project the directory holds when the name is
    /// empty, and reports how many declarations each of them binds.
    /// </summary>
    void RefreshSources();

    SessionLoadResult Load(string? project, System.Threading.CancellationToken cancellationToken, bool forceReload = false);

    /// <summary>
    /// Reloads every project whose compilation holds one of the given files, and returns what the
    /// reload produced. It exists for the one caller that writes: a change of a file makes the
    /// compilation that describes it out of date, and a caller that has just written should not have to
    /// remember a separate call before asking about the code it wrote.
    /// </summary>
    /// <remarks>
    /// Only the projects that compile the file are reloaded, and a project that holds none of them is
    /// not touched: a reload asks the SDK how a project is built, which is the expensive call of a
    /// session, and a rename of one file must not pay for the whole solution.
    /// </remarks>
    SessionLoadResult Refresh(IReadOnlyList<string> files, System.Threading.CancellationToken cancellationToken);

    /// <summary>
    /// The number of the generation of this session: it goes up by one every time a load changes what
    /// the session holds. An answer names the generation it was produced from, so a caller can tell
    /// whether two answers describe the same code without comparing their contents.
    /// </summary>
    int Generation { get; }

    /// <summary>The compilation of a project this session holds, or <c>null</c> when it holds none.</summary>
    LoadedProject? Find(string project);

    /// <summary>Every project of the directory, whether or not its compilation is loaded.</summary>
    IReadOnlyList<string> Projects { get; }

    /// <summary>
    /// The projects whose compilation this session holds, in the order they were loaded. A query over
    /// declarations reads this and never loads a project itself: loading is the expensive call, and a
    /// search must not pay for a project the caller did not ask about.
    /// </summary>
    IReadOnlyList<LoadedProject> LoadedProjects { get; }
}

/// <summary>What one load produced: the projects it reached and why it stopped at the map when it did.</summary>
public sealed class SessionLoadResult
{
    public string Root { get; set; } = string.Empty;

    /// <summary>The level the answer was obtained at: <c>compilation</c> once a project binds.</summary>
    public string Tier { get; set; } = SessionTiers.Map;

    /// <summary>Why a level above the map was not reached, or an empty string when it was.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The generation of the session after the load, which is what the next answer names.</summary>
    public int Generation { get; set; }

    /// <summary>
    /// True when a source file changed after a compilation of this session was built. A load that just
    /// compiled a project reports it fresh.
    /// </summary>
    public bool Stale { get; set; }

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

    /// <summary>
    /// The request the compilation was built from. It is kept so a query can hand the same request to
    /// the extractor of the map: the answer of a session then describes a project exactly as a map of
    /// the same project does, rather than in a shape of its own.
    /// </summary>
    [JsonIgnore]
    public IndexRequest? Request { get; set; }

    /// <summary>
    /// Canonical paths of the projects this one references. They are kept so a project that references
    /// this one receives the compilations this one depends on: a reference replaced by a compilation
    /// carries the code of that project and not its own references.
    /// </summary>
    [JsonIgnore]
    public List<string> ProjectReferencePaths { get; } = new List<string>();

    /// <summary>The generation of the session this compilation was built in.</summary>
    public int Generation { get; set; }

    /// <summary>
    /// The state of every source file when this compilation was built: its length and its last write
    /// time. A compilation is a statement about the files as they were, and comparing these with the
    /// files as they are is what lets an answer say that it may no longer describe the code.
    /// </summary>
    private HashSet<string>? _inputs;

    internal void CaptureInputs()
    {
        _inputs = new HashSet<string>(Inputs(), StringComparer.Ordinal);
        foreach (var path in _inputs)
        {
            if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && FileStamp.Of(path) is { } stamp)
            {
                Stamps[path] = stamp;
            }
        }
    }

    private IEnumerable<string> Inputs()
    {
        var directory = Path.GetDirectoryName(ProjectPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) yield break;
        var pending = new Stack<string>();
        pending.Push(directory);
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var path in Directory.EnumerateFileSystemEntries(current, "*", options))
            {
                if (Directory.Exists(path))
                {
                    if (Path.GetFileName(path) is not ("obj" or "bin" or ".git" or ".vs" or "node_modules"))
                        pending.Push(path);
                }
                else if (Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".csproj" or ".props" or ".targets" or ".slnx" or ".sln")
                    yield return path;
            }
        }

        var assets = Path.Combine(directory, "obj", "project.assets.json");
        if (File.Exists(assets)) yield return assets;
        for (var parent = Path.GetDirectoryName(directory); parent != null; parent = Path.GetDirectoryName(parent))
        {
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json" })
            {
                var path = Path.Combine(parent, name);
                if (File.Exists(path)) yield return path;
            }
        }
    }

    [JsonIgnore]
    public Dictionary<string, FileStamp> Stamps { get; } = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when a source file changed after this compilation was built. A deleted file is a change as
    /// well: the compilation still holds it, and the code in front of the person does not.
    /// </summary>
    internal bool InventoryChanged => _inputs != null && !_inputs.SetEquals(Inputs());

    public bool IsStale() => ChangeCode().Length != 0;

    internal string ChangeCode()
    {
        if (InventoryChanged) return "input_set_changed";

        foreach (var pair in Stamps)
        {
            var current = FileStamp.Of(pair.Key);
            if (current == null || !current.Equals(pair.Value))
            {
                return pair.Key.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    ? "source_changed" : "build_input_changed";
            }
        }

        return string.Empty;
    }
}

/// <summary>The state of one file: its length and its last write time.</summary>
public readonly struct FileStamp : IEquatable<FileStamp>
{
    public FileStamp(long length, long ticks)
    {
        Length = length;
        Ticks = ticks;
    }

    public long Length { get; }

    public long Ticks { get; }

    /// <summary>The state of a file, or <c>null</c> when it does not exist.</summary>
    public static FileStamp? Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.Length, info.LastWriteTimeUtc.Ticks) : null;
    }

    public bool Equals(FileStamp other) => Length == other.Length && Ticks == other.Ticks;

    public override bool Equals(object? obj) => obj is FileStamp other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Length, Ticks);
}
