namespace AI.Assist.Abstractions;

/// <summary>
/// Paths of the map are always relative, with forward slashes, and never start with a slash. An
/// interface, so a service that builds a path receives the rules instead of a global helper, and a test
/// can hold a fake that records what was asked.
/// </summary>
public interface IMapPaths
{
    string Normalize(string path);

    /// <summary>
    /// An absolute path without <c>.</c>, <c>..</c> or a trailing separator, with forward slashes.
    /// Two spellings of one directory then compare equal, which is what the map relies on: MSBuild
    /// writes <c>D:\repo\samples\..\</c> where a reader expects <c>D:/repo</c>.
    /// </summary>
    string Canonicalize(string path);

    string TrimTrailingSlash(string path);

    /// <summary>
    /// A path relative to <paramref name="baseDirectory"/>, with forward slashes. A path outside the
    /// base directory keeps its full normalized form, so the map never pretends a file is local.
    /// </summary>
    string Relative(string baseDirectory, string path);

    string Combine(string left, string right);

    /// <summary>The final segment with its extension, used to name files and identify projects.</summary>
    string FileName(string path);

    /// <summary>The final segment without its extension.</summary>
    string Stem(string path);

    string DirectoryOf(string path);

    string ToFull(string baseDirectory, string path);

    bool IsRooted(string path);

    /// <summary>
    /// True when <paramref name="path"/> is inside <paramref name="root"/> or is the root itself.
    /// A comparison on Windows paths ignores case and never depends on the current directory.
    /// </summary>
    bool IsWithin(string root, string path);

    /// <summary>A name that is safe as a single file or directory segment on every platform.</summary>
    string Sanitize(string name);
}
