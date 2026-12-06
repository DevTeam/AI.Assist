using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>The outcome of one install or remove step, so a caller can report it without re-reading files.</summary>
public sealed class InstallChange
{
    public InstallChange(string path, string action)
    {
        Path = path;
        Action = action;
    }

    /// <summary>Repository-relative path, with forward slashes.</summary>
    public string Path { get; }

    /// <summary>install, update, remove, keep or skip.</summary>
    public string Action { get; }
}

/// <summary>
/// Installs the guidance of the tool into a repository without ever overwriting a file it does not
/// own. Ownership is a SHA256 manifest, so a hand-edited file is kept and reported instead of lost.
/// </summary>
public sealed class AgentsInstaller
{
    private readonly string _root;

    public AgentsInstaller(string repositoryRoot)
    {
        _root = MapPaths.TrimTrailingSlash(repositoryRoot.Replace('\\', '/'));
    }

    public List<InstallChange> Install(IEnumerable<KeyValuePair<string, string>> files, string block, bool dryRun, out List<string> conflicts)
    {
        conflicts = new List<string>();
        var changes = new List<InstallChange>();
        var manifest = ReadManifest();
        var owned = new Dictionary<string, string>(manifest, StringComparer.Ordinal);

        var ordered = new List<KeyValuePair<string, string>>(files);
        ordered.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        foreach (var pair in ordered)
        {
            var path = SafePath(pair.Key);
            if (path == null)
            {
                conflicts.Add("Path escapes the repository: " + pair.Key);
                continue;
            }

            var content = Normalize(pair.Value);
            var bytes = Encoding.UTF8.GetBytes(content);
            if (File.Exists(path))
            {
                var existing = File.ReadAllBytes(path);
                if (BytesEqual(existing, bytes))
                {
                    owned[pair.Key] = Hashing.Sha256(existing);
                    changes.Add(new InstallChange(pair.Key, "keep"));
                    continue;
                }

                string? hash;
                if (!owned.TryGetValue(pair.Key, out hash) || !string.Equals(hash, Hashing.Sha256(existing), StringComparison.Ordinal))
                {
                    // Someone else wrote this file. Refusing is the only safe answer.
                    conflicts.Add("Refusing to overwrite a file this tool does not own: " + pair.Key);
                    continue;
                }

                changes.Add(new InstallChange(pair.Key, "update"));
                if (!dryRun)
                {
                    Write(path, bytes);
                }

                owned[pair.Key] = Hashing.Sha256(bytes);
                continue;
            }

            changes.Add(new InstallChange(pair.Key, "install"));
            if (!dryRun)
            {
                Write(path, bytes);
            }

            owned[pair.Key] = Hashing.Sha256(bytes);
        }

        foreach (var instruction in new[] { "AGENTS.md", "CLAUDE.md" })
        {
            var result = InstallBlock(instruction, block, dryRun);
            if (result != null)
            {
                changes.Add(result);
            }
        }
        if (!dryRun)
        {
            WriteManifest(owned);
        }

        return changes;
    }

    public List<InstallChange> Remove(IEnumerable<string> ownedPaths, string block, bool dryRun)
    {
        var changes = new List<InstallChange>();
        var manifest = ReadManifest();
        var remaining = new Dictionary<string, string>(StringComparer.Ordinal);

        var ordered = new List<string>(ownedPaths);
        ordered.Sort(StringComparer.Ordinal);
        foreach (var relative in ordered)
        {
            var path = SafePath(relative);
            if (path == null || !File.Exists(path))
            {
                continue;
            }

            var existing = File.ReadAllBytes(path);
            string? hash;
            if (!manifest.TryGetValue(relative, out hash) || !string.Equals(hash, Hashing.Sha256(existing), StringComparison.Ordinal))
            {
                // A file changed after install belongs to the user from now on.
                changes.Add(new InstallChange(relative, "keep"));
                remaining[relative] = Hashing.Sha256(existing);
                continue;
            }

            changes.Add(new InstallChange(relative, "remove"));
            if (!dryRun)
            {
                File.Delete(path);
                DeleteEmptyParents(path);
            }
        }

        foreach (var instruction in new[] { "AGENTS.md", "CLAUDE.md" })
        {
            var result = RemoveBlock(instruction, block, dryRun);
            if (result != null)
            {
                changes.Add(result);
            }
        }

        if (!dryRun)
        {
            WriteManifest(remaining);
        }

        return changes;
    }

    /// <summary>Paths the tool installed, as recorded by the manifest.</summary>
    public Dictionary<string, string> ReadManifest()
    {
        var path = Path.Combine(_root, MapSchema.InstallManifestFileName);
        var entries = NdJson.Read<InstallManifestEntry>(path);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!string.IsNullOrEmpty(entry.Path) && !string.IsNullOrEmpty(entry.Sha256))
            {
                result[entry.Path] = entry.Sha256;
            }
        }

        return result;
    }

    private void WriteManifest(Dictionary<string, string> owned)
    {
        var path = Path.Combine(_root, MapSchema.InstallManifestFileName);
        if (owned.Count == 0)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return;
        }

        var keys = new List<string>(owned.Keys);
        keys.Sort(StringComparer.Ordinal);
        var builder = new StringBuilder();
        foreach (var key in keys)
        {
            builder.Append(NdJson.Serialize(new InstallManifestEntry { Path = key, Sha256 = owned[key] })).Append('\n');
        }

        NdJson.WriteText(path, builder.ToString());
    }

    private InstallChange? InstallBlock(string relative, string block, bool dryRun)
    {
        var path = SafePath(relative);
        if (path == null)
        {
            return null;
        }

        // The asset is a whole document: a heading and the marked block. Only the marked part is owned
        // by the tool, so a re-install replaces exactly that part and never repeats the heading.
        var normalized = Normalize(block).TrimEnd('\n');
        var blockStart = normalized.IndexOf(MapSchema.BeginMarker, StringComparison.Ordinal);
        var preamble = blockStart > 0 ? normalized.Substring(0, blockStart) : string.Empty;
        var marked = blockStart >= 0 ? normalized.Substring(blockStart) : normalized;

        var existing = File.Exists(path) ? NdJson.ReadText(path) : string.Empty;
        var start = existing.IndexOf(MapSchema.BeginMarker, StringComparison.Ordinal);
        var end = existing.IndexOf(MapSchema.EndMarker, StringComparison.Ordinal);
        if ((start >= 0) != (end >= 0) || (end >= 0 && end < start))
        {
            // Half a block is a broken block: a person edited it and only they can repair it.
            return new InstallChange(relative, "skip");
        }

        string updated;
        if (start >= 0)
        {
            updated = existing.Substring(0, start) + marked + existing.Substring(end + MapSchema.EndMarker.Length);
        }
        else
        {
            var separator = existing.Length == 0 ? string.Empty : existing.EndsWith("\n", StringComparison.Ordinal) ? "\n" : "\n\n";
            updated = existing + separator + preamble + marked + "\n";
        }

        if (string.Equals(updated, existing, StringComparison.Ordinal))
        {
            return new InstallChange(relative, "keep");
        }

        if (!dryRun)
        {
            Write(path, Encoding.UTF8.GetBytes(updated));
        }

        return new InstallChange(relative, start >= 0 ? "update" : "install");
    }

    private InstallChange? RemoveBlock(string relative, string block, bool dryRun)
    {
        var path = SafePath(relative);
        if (path == null || !File.Exists(path))
        {
            return null;
        }

        // The heading the tool placed above the block goes with it; a heading a person added stays.
        var normalized = Normalize(block).TrimEnd('\n');
        var blockStart = normalized.IndexOf(MapSchema.BeginMarker, StringComparison.Ordinal);
        var preamble = blockStart > 0 ? normalized.Substring(0, blockStart).Trim('\n') : string.Empty;

        var existing = NdJson.ReadText(path);
        var start = existing.IndexOf(MapSchema.BeginMarker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var end = existing.IndexOf(MapSchema.EndMarker, start, StringComparison.Ordinal);
        if (end < 0)
        {
            return new InstallChange(relative, "skip");
        }

        var tailStart = end + MapSchema.EndMarker.Length;
        var head = existing.Substring(0, start).TrimEnd('\n');
        if (preamble.Length > 0 && head.EndsWith(preamble, StringComparison.Ordinal))
        {
            // The heading is exactly the one the tool wrote and nothing followed it, so it belongs to
            // the install and is removed together with the block.
            head = head.Substring(0, head.Length - preamble.Length).TrimEnd('\n');
        }

        var tail = existing.Substring(tailStart).TrimStart('\n');
        var updated = head.Length > 0 && tail.Length > 0 ? head + "\n\n" + tail : head + tail;
        updated = updated.TrimEnd('\n');
        if (updated.Length > 0)
        {
            updated += "\n";
        }

        if (!dryRun)
        {
            if (updated.Length == 0)
            {
                File.Delete(path);
            }
            else
            {
                Write(path, Encoding.UTF8.GetBytes(updated));
            }
        }

        return new InstallChange(relative, updated.Length == 0 ? "remove" : "update");
    }

    private void DeleteEmptyParents(string path)
    {
        var directory = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(directory) && MapPaths.IsWithin(_root, directory.Replace('\\', '/'))
               && !string.Equals(MapPaths.TrimTrailingSlash(directory.Replace('\\', '/')), _root, StringComparison.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(directory) || Directory.GetFileSystemEntries(directory).Length > 0)
            {
                return;
            }

            Directory.Delete(directory);
            directory = Path.GetDirectoryName(directory);
        }
    }

    private static void Write(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, bytes);
    }

    private static bool BytesEqual(byte[] left, byte[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace("\r", "\n");

    /// <summary>
    /// Resolves a repository-relative path and refuses anything that leaves the repository or follows
    /// a link, so an install can never write outside the repository it was asked about.
    /// </summary>
    private string? SafePath(string relative)
    {
        var normalized = MapPaths.Normalize(relative);
        if (MapPaths.IsRooted(normalized) || normalized.IndexOf("..", StringComparison.Ordinal) >= 0)
        {
            return null;
        }

        var full = Path.Combine(_root.Replace('/', Path.DirectorySeparatorChar), normalized.Replace('/', Path.DirectorySeparatorChar));
        var fullNormalized = full.Replace('\\', '/');
        if (!MapPaths.IsWithin(_root, fullNormalized))
        {
            return null;
        }

        var current = _root;
        foreach (var segment in normalized.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            current = current + "/" + segment;
            var existing = current.Replace('/', Path.DirectorySeparatorChar);
            if ((File.Exists(existing) || Directory.Exists(existing))
                && (File.GetAttributes(existing) & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }
        }

        return full;
    }
}

/// <summary>One owned file of the install manifest.</summary>
public sealed class InstallManifestEntry
{
    public string Path { get; set; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;
}
