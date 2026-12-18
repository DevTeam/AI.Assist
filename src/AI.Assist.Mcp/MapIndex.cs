using System;
using System.Collections.Generic;

namespace AI.Assist.Mcp;

/// <summary>
/// The declarations a build wrote down: the maps of the last build in <c>obj/ai/</c> and the snapshot a
/// person published into <c>.ai/</c>.
/// </summary>
/// <remarks>
/// This is the level a session answers at when it cannot compile: it holds no semantic model, so it
/// knows the declarations and the edges of the last build and not the code as it is now. It costs a file
/// read, which is why a session always has it as a floor.
/// </remarks>
public interface IMapIndex
{
    /// <summary>
    /// The declarations of the repository, from the maps of the last build and, when they hold none,
    /// from the snapshot. An empty list means the repository was never built, which is not an error.
    /// </summary>
    IReadOnlyList<Abstractions.SymbolEntry> Symbols { get; }

    /// <summary>The names the reader can quote: the work directories and the snapshot that were read.</summary>
    IReadOnlyList<string> Sources { get; }

    /// <summary>Why the index is empty, or an empty string when it holds declarations.</summary>
    string Reason { get; }
}

/// <summary>The reader of the maps of a repository, loaded once per session.</summary>
public sealed class MapIndex : IMapIndex
{
    private readonly object _gate = new();
    private readonly Core.IServices _services;
    private readonly string _root;
    private IReadOnlyList<Abstractions.SymbolEntry>? _symbols;
    private IReadOnlyList<string>? _sources;
    private string? _reason;

    public MapIndex(string root, Core.IServices services)
    {
        _root = services.Paths.Canonicalize(root);
        _services = services;
    }

    public IReadOnlyList<Abstractions.SymbolEntry> Symbols
    {
        get
        {
            Load();
            return _symbols!;
        }
    }

    public IReadOnlyList<string> Sources
    {
        get
        {
            Load();
            return _sources!;
        }
    }

    public string Reason
    {
        get
        {
            Load();
            return _reason!;
        }
    }

    /// <summary>
    /// Reads the maps once. A later call returns what was read: the map of a repository does not change
    /// while a session answers questions, and a reader that re-read the whole map per question would
    /// turn a cheap answer into a slow one.
    /// </summary>
    private void Load()
    {
        lock (_gate)
        {
            if (_symbols != null)
            {
                return;
            }

            var symbols = new List<Abstractions.SymbolEntry>();
            var sources = new List<string>();

            // The maps of the last build first: they are the descriptions of the code that was compiled
            // last, and a snapshot may describe an older revision.
            foreach (var directory in _services.MapWriter.EnumerateWorkDirectories(_root))
            {
                var index = _services.MapWriter.Read(directory);
                if (index.Symbols.Count == 0)
                {
                    continue;
                }

                symbols.AddRange(index.Symbols);
                sources.Add(_services.Paths.Relative(_root, directory));
            }

            var reason = string.Empty;
            if (symbols.Count == 0)
            {
                var snapshot = _services.SnapshotWriter.Read(_root);
                if (snapshot != null)
                {
                    foreach (var file in snapshot.SymbolFiles)
                    {
                        var path = System.IO.Path.Combine(
                            _root,
                            Abstractions.IMapSchema.SnapshotDirectory,
                            file.Replace('/', System.IO.Path.DirectorySeparatorChar));

                        foreach (var entry in _services.NdJson.Read<Abstractions.SymbolEntry>(path))
                        {
                            symbols.Add(entry);
                        }

                        sources.Add(Abstractions.IMapSchema.SnapshotDirectory + "/" + file);
                    }
                }
            }

            if (symbols.Count == 0)
            {
                reason = "Neither a build map in " + Abstractions.IMapSchema.WorkDirectory + "/ nor a snapshot in "
                         + Abstractions.IMapSchema.SnapshotDirectory + "/ was found under " + _root
                         + ". Run a build, or dotnet ai-assist publish.";
            }

            // The same declaration reaches the index twice when a project is built for several
            // frameworks. A caller asks about a declaration, not about a compilation, so the first
            // occurrence is kept and the rest are dropped.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var unique = new List<Abstractions.SymbolEntry>(symbols.Count);
            foreach (var entry in symbols)
            {
                if (seen.Add(entry.Id))
                {
                    unique.Add(entry);
                }
            }

            unique.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));

            _symbols = unique;
            _sources = sources;
            _reason = reason;
        }
    }
}
