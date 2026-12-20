using System;
using System.IO;
using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Common;

/// <summary>Paths of the map are always relative, with forward slashes, and never start with a slash.</summary>
public sealed class MapPaths : IMapPaths
{
    public string Normalize(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return string.Empty;
        }

        return path.Replace('\\', '/');
    }

    public string Canonicalize(string path)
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

    public string TrimTrailingSlash(string path)
    {
        var normalized = Normalize(path);
        while (normalized.Length > 1 && normalized.EndsWith("/", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(0, normalized.Length - 1);
        }

        return normalized;
    }

    public string Relative(string baseDirectory, string path)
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

    public string Combine(string left, string right)
    {
        if (string.IsNullOrEmpty(left))
        {
            return Normalize(right).TrimStart('/');
        }

        return TrimTrailingSlash(left) + "/" + Normalize(right).TrimStart('/');
    }

    public string FileName(string path)
    {
        var normalized = TrimTrailingSlash(Normalize(path));
        var slash = normalized.LastIndexOf('/');
        return slash >= 0 ? normalized.Substring(slash + 1) : normalized;
    }

    public string Stem(string path)
    {
        var name = FileName(path);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name.Substring(0, dot) : name;
    }

    public string DirectoryOf(string path)
    {
        var normalized = TrimTrailingSlash(Normalize(path));
        var slash = normalized.LastIndexOf('/');
        return slash > 0 ? normalized.Substring(0, slash) : string.Empty;
    }

    public string ToFull(string baseDirectory, string path)
    {
        var normalized = Normalize(path);
        if (IsRooted(normalized))
        {
            return normalized;
        }

        return Combine(baseDirectory, normalized);
    }

    public bool IsRooted(string path)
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

    public bool IsWithin(string root, string path)
    {
        var normalizedRoot = TrimTrailingSlash(Normalize(root));
        var normalizedPath = TrimTrailingSlash(Normalize(path));
        if (string.Equals(normalizedRoot, normalizedPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalizedPath.StartsWith(normalizedRoot + "/", StringComparison.OrdinalIgnoreCase);
    }

    public string Sanitize(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var symbol in name)
        {
            builder.Append(char.IsLetterOrDigit(symbol) || symbol == '.' || symbol == '_' || symbol == '-' ? symbol : '_');
        }

        return builder.ToString();
    }
}
