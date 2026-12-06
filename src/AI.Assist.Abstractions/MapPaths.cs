using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AI.Assist.Abstractions;

/// <summary>Paths of the map are always relative, with forward slashes, and never start with a slash.</summary>
public static class MapPaths
{
    public static string Normalize(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        return path.Replace('\\', '/');
    }

    /// <summary>
    /// An absolute path without <c>.</c>, <c>..</c> or a trailing separator, with forward slashes.
    /// Two spellings of one directory then compare equal, which is what the map relies on: MSBuild
    /// writes <c>D:\repo\samples\..\</c> where a reader expects <c>D:/repo</c>.
    /// </summary>
    public static string Canonicalize(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        try
        {
            return TrimTrailingSlash(Normalize(Path.GetFullPath(path)));
        }
        catch (ArgumentException)
        {
            return TrimTrailingSlash(Normalize(path));
        }
        catch (NotSupportedException)
        {
            return TrimTrailingSlash(Normalize(path));
        }
    }

    public static string TrimTrailingSlash(string path)
    {
        var normalized = Normalize(path);
        while (normalized.Length > 1 && normalized.EndsWith("/", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(0, normalized.Length - 1);
        }

        return normalized;
    }

    /// <summary>
    /// A path relative to <paramref name="baseDirectory"/>, with forward slashes. A path outside the
    /// base directory keeps its full normalized form, so the map never pretends a file is local.
    /// </summary>
    public static string Relative(string baseDirectory, string path)
    {
        var root = TrimTrailingSlash(baseDirectory);
        var full = TrimTrailingSlash(Normalize(path));

        if (string.IsNullOrEmpty(root))
        {
            return full.TrimStart('/');
        }

        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        if (full.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
        {
            return full.Substring(root.Length + 1);
        }

        return full.TrimStart('/');
    }

    public static string Combine(string left, string right)
    {
        if (string.IsNullOrEmpty(left))
        {
            return Normalize(right).TrimStart('/');
        }

        return TrimTrailingSlash(left) + "/" + Normalize(right).TrimStart('/');
    }

    /// <summary>The final segment with its extension, used to name files and identify projects.</summary>
    public static string FileName(string path)
    {
        var normalized = TrimTrailingSlash(Normalize(path));
        var slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized.Substring(slash + 1) : normalized;
    }

    /// <summary>The final segment without its extension.</summary>
    public static string Stem(string path)
    {
        var name = FileName(path);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name.Substring(0, dot) : name;
    }

    public static string DirectoryOf(string path)
    {
        var normalized = TrimTrailingSlash(Normalize(path));
        var slash = normalized.LastIndexOf('/');
        return slash > 0 ? normalized.Substring(0, slash) : string.Empty;
    }

    public static string ToFull(string baseDirectory, string path)
    {
        var normalized = Normalize(path);
        if (IsRooted(normalized))
        {
            return normalized;
        }

        return Combine(baseDirectory, normalized);
    }

    public static bool IsRooted(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        if (path[0] == '/')
        {
            return true;
        }

        return path.Length >= 2 && path[1] == ':';
    }

    /// <summary>
    /// True when <paramref name="path"/> is inside <paramref name="root"/> or is the root itself.
    /// A comparison on Windows paths ignores case and never depends on the current directory.
    /// </summary>
    public static bool IsWithin(string root, string path)
    {
        var normalizedRoot = TrimTrailingSlash(Normalize(root));
        var normalizedPath = TrimTrailingSlash(Normalize(path));
        if (string.Equals(normalizedRoot, normalizedPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalizedPath.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A name that is safe as a single file or directory segment on every platform.</summary>
    public static string Sanitize(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var symbol in name)
        {
            builder.Append(char.IsLetterOrDigit(symbol) || symbol == '.' || symbol == '_' || symbol == '-' ? symbol : '_');
        }

        return builder.ToString();
    }
}
