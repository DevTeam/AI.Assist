using System.Collections.Generic;

namespace AI.Assist.Abstractions;

/// <summary>
/// Hashes of the map. Every hash is lowercase hexadecimal of SHA256 over UTF-8 without a byte order
/// mark. It is an interface so a caller receives one instance from the composition instead of reaching
/// a static method, and so a test can substitute it.
/// </summary>
public interface IHashing
{
    string Sha256(string text);

    string Sha256(byte[] bytes);

    string Hex(byte[] bytes);

    /// <summary>
    /// A stable hash of a set of parts. The parts are sorted with <see cref="System.StringComparer.Ordinal"/>
    /// before hashing, so the result never depends on file system enumeration order or machine culture.
    /// </summary>
    string OfSet(IEnumerable<string> parts);
}
