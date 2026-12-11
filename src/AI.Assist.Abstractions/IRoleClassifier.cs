using System.Collections.Generic;

namespace AI.Assist.Abstractions;

/// <summary>
/// Assigns a file or a project to src, test, docs or other. The role decides how much the map says
/// about it: a test project keeps one-line cards and no reverse edges, a source project keeps both.
/// </summary>
public interface IRoleClassifier
{
    string Classify(string projectPath, string filePath);

    bool IsTest(string path);

    bool IsTestProject(string projectPath, string projectName);

    bool HasSegment(string path, string segment);

    bool Contains(string text, string fragment);

    /// <summary>Segments of a path without the empty ones, so a report never shows a double slash.</summary>
    string[] Segments(string path);

    string[] Sorted(IEnumerable<string> values);
}
