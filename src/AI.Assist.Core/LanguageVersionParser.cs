using System;
using System.Globalization;
using Microsoft.CodeAnalysis.CSharp;

namespace AI.Assist.Core;

/// <summary>Turns a configured language version name into the Roslyn enum value.</summary>
public sealed class LanguageVersionParser : ILanguageVersionParser
{
    public LanguageVersion Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return LanguageVersion.Latest;
        }

        var normalized = value!.Trim();
        if (normalized.StartsWith("C#", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized.Substring(2).Trim();
        }

        if (normalized.StartsWith("ISO-", StringComparison.OrdinalIgnoreCase))
        {
            return LanguageVersion.Default;
        }

        // "11.0" and "11" both name C# 11. A newer number than the Roslyn build knows falls back to
        // the newest version, which is the behaviour of the compiler property itself.
        var numeric = normalized.Replace(".", string.Empty);
        int major;
        if (int.TryParse(numeric, NumberStyles.Integer, CultureInfo.InvariantCulture, out major))
        {
            var name = "CSharp" + major.ToString(CultureInfo.InvariantCulture);
            LanguageVersion version;
            if (Enum.TryParse(name, true, out version))
            {
                return version;
            }

            return LanguageVersion.Latest;
        }

        LanguageVersion parsed;
        if (Enum.TryParse(normalized, true, out parsed))
        {
            return parsed;
        }

        return LanguageVersion.Latest;
    }
}
