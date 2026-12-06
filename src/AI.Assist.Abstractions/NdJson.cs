using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AI.Assist.Abstractions;

/// <summary>
/// Writes and reads the line-delimited JSON files of the map. One record is one line, so two runs
/// produce the same bytes, a diff is readable and a shell can filter the file without a parser.
/// </summary>
public static class NdJson
{
    private static readonly JsonSerializerOptions Options = new()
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

    public static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, Options);

    public static void Write<T>(string path, IEnumerable<T> items, Comparison<T> comparison, out int count)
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

    /// <summary>The same lines as <see cref="Write{T}"/> returns, without touching the disk.</summary>
    public static string SerializeAll<T>(IEnumerable<T> items, Comparison<T> comparison, out int count)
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

    public static T[] Read<T>(string path)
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

            var item = JsonSerializer.Deserialize<T>(line, Options);
            if (item != null)
            {
                result.Add(item);
            }
        }

        return result.ToArray();
    }

    /// <summary>Writes UTF-8 without a byte order mark and with <c>\n</c> line breaks only.</summary>
    public static void WriteText(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
        var bytes = new UTF8Encoding(false).GetBytes(normalized);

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

    public static string ReadText(string path)
    {
        var text = File.ReadAllText(path);
        return text.Replace("\r\n", "\n").Replace("\r", "\n");
    }

    public static string ToInvariant(long value) =>
        value.ToString(CultureInfo.InvariantCulture);

    public static string ToInvariant(int value) =>
        value.ToString(CultureInfo.InvariantCulture);
}
