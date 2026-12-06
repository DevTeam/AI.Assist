using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AI.Assist.Cli;

/// <summary>The files the tool embeds, so an install never depends on the repository it lives in.</summary>
public static class Assets
{
    public const string AgentsBlockName = "AGENTS.md";

    public static Dictionary<string, string> Read()
    {
        var assembly = typeof(Assets).Assembly;
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith("ai-assist/", StringComparison.Ordinal))
            {
                continue;
            }

            var stream = assembly.GetManifestResourceStream(name);
            if (stream == null)
            {
                continue;
            }

            using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                var relative = name.Substring("ai-assist/".Length).Replace('\\', '/');
                assets[relative] = reader.ReadToEnd();
            }
        }

        return assets;
    }

    /// <summary>The install plan: the agent instruction block plus the skill and its references.</summary>
    public static Dictionary<string, string> InstallFiles()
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

    public static string? Block()
    {
        var assets = Read();
        string? block;
        return assets.TryGetValue(AgentsBlockName, out block) ? block : null;
    }

    public static string Sha256(string text)
    {
        using (var algorithm = SHA256.Create())
        {
            return Hex(algorithm.ComputeHash(new UTF8Encoding(false).GetBytes(text)));
        }
    }

    private static string Hex(byte[] bytes)
    {
        var builder = new StringBuilder(bytes.Length * 2);
        foreach (var value in bytes)
        {
            builder.Append("0123456789abcdef"[value >> 4]).Append("0123456789abcdef"[value & 0x0F]);
        }

        return builder.ToString();
    }
}
