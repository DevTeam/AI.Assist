using System;
using System.Collections.Generic;

namespace AI.Assist.Abstractions;

/// <summary>
/// Writes and reads the line-delimited JSON files of the map. One record is one line, so two runs
/// produce the same bytes, a diff is readable and a shell can filter the file without a parser.
/// </summary>
public interface INdJson
{
    string Serialize<T>(T value);

    void Write<T>(string path, IEnumerable<T> items, Comparison<T> comparison, out int count);

    /// <summary>The same lines as <see cref="Write{T}"/> returns, without touching the disk.</summary>
    string SerializeAll<T>(IEnumerable<T> items, Comparison<T> comparison, out int count);

    T[] Read<T>(string path);

    /// <summary>
    /// One record from one line. The map files hold records of one type, but a facts file holds
    /// records of several kinds, and a reader that dispatches on the kind needs one line at a time.
    /// Returns <c>null</c> for an empty line or text that is not a JSON object.
    /// </summary>
    T? Deserialize<T>(string line)
        where T : class;

    /// <summary>Writes UTF-8 without a byte order mark and with <c>\n</c> line breaks only.</summary>
    void WriteText(string path, string content);

    string ReadText(string path);

    string ToInvariant(long value);

    string ToInvariant(int value);
}
