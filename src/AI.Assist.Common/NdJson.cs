using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AI.Assist.Abstractions;

namespace AI.Assist.Common;

/// <summary>
/// Writes and reads the line-delimited JSON files of the map. One record is one line, so two runs
/// produce the same bytes, a diff is readable and a shell can filter the file without a parser.
/// </summary>
public sealed class NdJson : INdJson
{
    private readonly JsonSerializerOptions _options = new()
    {
        // The map is read by tools and models, not browsers: do not escape '+' or non-ASCII letters
        // of identifiers, because an escaped name no longer matches a grep in sources.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,

        // The documented field names are lower camel case, so a reader copies a name from the
        // reference into a jq filter without a second look.
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase
    };

    public string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, _options);

    public void Write<T>(string path, IEnumerable<T> items, Comparison<T> comparison, out int count)
    {
        var list = new List<T>();
        foreach (var item in items)
        {
            list.Add(item);
        }

        list.Sort(comparison);
        var builder = new StringBuilder();
        foreach (var item in list)
        {
            builder.Append(Serialize(item)).Append('\n');
        }

        WriteText(path, builder.ToString());
        count = list.Count;
    }

    public string SerializeAll<T>(IEnumerable<T> items, Comparison<T> comparison, out int count)
    {
        var list = new List<T>();
        foreach (var item in items)
        {
            list.Add(item);
        }

        list.Sort(comparison);
        var builder = new StringBuilder();
        foreach (var item in list)
        {
            builder.Append(Serialize(item)).Append('\n');
        }

        count = list.Count;
        return builder.ToString();
    }

    public T[] Read<T>(string path)
    {
        if (!File.Exists(path))
        {
            return Array.Empty<T>();
        }

        var result = new List<T>();
        foreach (var line in File.ReadAllLines(path))
        {
            if (string.IsNullOrEmpty(line) || line.Trim().Length == 0)
            {
                continue;
            }

            var item = JsonSerializer.Deserialize<T>(line, _options);
            if (item != null)
            {
                result.Add(item);
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// One record of one line, for a file that mixes kinds of records. A line that is not an object,
    /// or that names a member the type does not have, yields <c>null</c> instead of failing the read:
    /// the rest of the file is still useful.
    /// </summary>
    public T? Deserialize<T>(string line)
        where T : class
    {
        if (string.IsNullOrEmpty(line) || line.Trim().Length == 0)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(line, _options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void WriteText(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
        var bytes = new UTF8Encoding(false).GetBytes(normalized);

        // A file whose bytes are already these bytes is left alone: a snapshot republished by every
        // build must not move the modification time of a tracked file that did not change.
        if (File.Exists(path) && SameBytes(path, bytes))
        {
            return;
        }

        // A reader (an IDE, an agent, a second build) may open the file at any moment. Writing a
        // temporary file and replacing the target never exposes a half-written map.
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(temporary, path, null);
                }
                else
                {
                    File.Move(temporary, path);
                }

                return;
            }
            catch (IOException) when (attempt < 5)
            {
                // Windows keeps a handle of the previous reader for a moment; retry briefly.
                System.Threading.Thread.Sleep(20 * (attempt + 1));
            }
            catch (UnauthorizedAccessException) when (attempt < 5)
            {
                System.Threading.Thread.Sleep(20 * (attempt + 1));
            }
        }
    }

    public string ReadText(string path)
    {
        var text = File.ReadAllText(path);
        return text.Replace("\r\n", "\n").Replace("\r", "\n");
    }

    /// <summary>
    /// True when the file holds exactly these bytes. A file that is busy or missing answers false and
    /// is written below, where the write retries and the caller decides how to report a failure.
    /// </summary>
    private static bool SameBytes(string path, byte[] bytes)
    {
        try
        {
            var existing = File.ReadAllBytes(path);
            if (existing.Length != bytes.Length)
            {
                return false;
            }

            for (var i = 0; i < bytes.Length; i++)
            {
                if (existing[i] != bytes[i])
                {
                    return false;
                }
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string ToInvariant(long value) =>
        value.ToString(CultureInfo.InvariantCulture);

    public string ToInvariant(int value) =>
        value.ToString(CultureInfo.InvariantCulture);
}
