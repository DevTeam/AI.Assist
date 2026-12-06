using System;
using System.Security.Cryptography;
using System.Text;

namespace AI.Assist.Abstractions;

/// <summary>Hashes of the map. Every hash is lowercase hexadecimal of SHA256 over UTF-8 without BOM.</summary>
public static class Hashing
{
    private const string Digits = "0123456789abcdef";

    public static string Sha256(string text) =>
        Sha256(new UTF8Encoding(false).GetBytes(text));

    public static string Sha256(byte[] bytes)
    {
        using var algorithm = SHA256.Create();
        return Hex(algorithm.ComputeHash(bytes));
    }

    public static string Hex(byte[] bytes)
    {
        var builder = new StringBuilder(bytes.Length * 2);
        foreach (var value in bytes)
        {
            builder.Append(Digits[value >> 4]).Append(Digits[value & 0x0F]);
        }

        return builder.ToString();
    }

    /// <summary>
    /// A stable hash of an ordered list of parts. Parts are sorted with <see cref="StringComparer.Ordinal"/>
    /// before hashing, so the result never depends on file system enumeration order or machine culture.
    /// </summary>
    public static string OfSet(System.Collections.Generic.IEnumerable<string> parts)
    {
        var list = new System.Collections.Generic.List<string>(parts);
        list.Sort(StringComparer.Ordinal);
        return Sha256(string.Join("\n", list));
    }
}
