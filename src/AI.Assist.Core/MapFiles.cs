using System;
using System.Collections.Generic;

namespace AI.Assist.Core;

/// <summary>
/// The files of one map as text, in the order they are written. A caller that has to know whether it
/// needs to write at all renders a map once and compares it with what is on disk, which keeps a
/// design-time build from touching <c>obj/ai/</c> when nothing the map describes has changed.
/// </summary>
public sealed class MapFiles : IEquatable<MapFiles>
{
    public MapFiles(IReadOnlyList<string> names, IReadOnlyList<string> contents)
    {
        if (names.Count != contents.Count)
        {
            throw new ArgumentException("A map has one content for every name.", nameof(contents));
        }

        Names = names;
        Contents = contents;
    }

    /// <summary>File names inside the work directory, in the order they are written.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The text of each file, at the same index as its name.</summary>
    public IReadOnlyList<string> Contents { get; }

    /// <summary>
    /// True when the directory already holds exactly these files. A missing file or a different
    /// content means the map of the disk describes another moment.
    /// </summary>
    public bool IsOnDisk(string workDirectory, AI.Assist.Abstractions.INdJson ndJson)
    {
        for (var i = 0; i < Names.Count; i++)
        {
            var path = System.IO.Path.Combine(workDirectory, Names[i]);
            try
            {
                if (!System.IO.File.Exists(path))
                {
                    return false;
                }

                // The reader of the map always sees \n: the writer normalizes to it, so a comparison
                // of the text is a comparison of the bytes.
                if (!string.Equals(ndJson.ReadText(path), Contents[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }
            catch (System.IO.IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        return true;
    }

    public bool Equals(MapFiles? other)
    {
        if (other == null || Names.Count != other.Names.Count)
        {
            return false;
        }

        for (var i = 0; i < Names.Count; i++)
        {
            if (!string.Equals(Names[i], other.Names[i], StringComparison.Ordinal)
                || !string.Equals(Contents[i], other.Contents[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as MapFiles);

    public override int GetHashCode()
    {
        var hash = 17;
        foreach (var content in Contents)
        {
            hash = (hash * 31) ^ StringComparer.Ordinal.GetHashCode(content);
        }

        return hash;
    }
}
