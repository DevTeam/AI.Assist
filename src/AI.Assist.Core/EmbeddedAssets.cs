using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AI.Assist.Core;

/// <summary>
/// The files the build embeds into the tool: the instruction block of the repository and the skill it
/// installs. They sit in resources rather than next to a file on disk, because the tool is packed and
/// installed into a repository that never had them.
/// </summary>
public interface IEmbeddedAssets
{
    /// <summary>Every embedded asset, keyed by its path after the <c>ai-assist/</c> prefix.</summary>
    Dictionary<string, string> Read();

    /// <summary>The install plan: the skill and its references, in their two agent directories.</summary>
    Dictionary<string, string> InstallFiles();

    /// <summary>The instruction block of the repository, or <c>null</c> when the build has none.</summary>
    string? Block();
}

/// <summary>The assets of the tool, read from the resources of this assembly.</summary>
public sealed class EmbeddedAssets : IEmbeddedAssets
{
    /// <summary>The asset that holds the instruction block.</summary>
    private const string AgentsBlockName = "AGENTS.md";

    private const string Prefix = "ai-assist/";

    public Dictionary<string, string> Read()
    {
        var assembly = typeof(EmbeddedAssets).Assembly;
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            using (var stream = assembly.GetManifestResourceStream(name))
            {
                if (stream == null)
                {
                    continue;
                }

                using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                {
                    var relative = name.Substring(Prefix.Length).Replace('\\', '/');
                    assets[relative] = reader.ReadToEnd();
                }
            }
        }

        return assets;
    }

    public Dictionary<string, string> InstallFiles()
    {
        var assets = Read();
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in assets)
        {
            if (string.Equals(pair.Key, AgentsBlockName, StringComparison.Ordinal))
            {
                continue;
            }

            // The skill lives in both the Codex and the Claude Code locations: the two agents read
            // different directories and the file is small enough to keep both in sync.
            if (pair.Key.StartsWith("skills/", StringComparison.Ordinal))
            {
                var suffix = pair.Key.Substring("skills/".Length);
                files[".agents/skills/" + suffix] = pair.Value;
                files[".claude/skills/" + suffix] = pair.Value;
            }
        }

        return files;
    }

    public string? Block()
    {
        var assets = Read();
        string? block;
        return assets.TryGetValue(AgentsBlockName, out block) ? block : null;
    }
}
