using System;
using System.Collections.Generic;

namespace AI.Assist.Abstractions;

/// <summary>
/// Assigns a file or a project to src, test, docs or other. The role decides how much the map says
/// about it: a test project keeps one-line cards and no reverse edges, a source project keeps both.
/// </summary>
public static class RoleClassifier
{
    public static string Classify(string projectPath, string filePath)
    {
        var path = "/" + MapPaths.Normalize(filePath).TrimStart('/');
        var project = "/" + MapPaths.Normalize(projectPath).TrimStart('/');

        if (IsTest(project) || IsTest(path))
        {
            return MapRoles.Test;
        }

        if (HasSegment(path, "docs") || HasSegment(path, "readme"))
        {
            return MapRoles.Document;
        }

        return MapRoles.Source;
    }

    public static bool IsTest(string path)
    {
        var normalized = "/" + MapPaths.Normalize(path).TrimStart('/');
        return HasSegment(normalized, "tests")
               || HasSegment(normalized, "test")
               || Contains(normalized, ".tests.")
               || Contains(normalized, ".test.")
               || Contains(normalized, ".integrationtests.")
               || Contains(normalized, ".usagetests.");
    }

    public static bool IsTestProject(string projectPath, string projectName)
    {
        return IsTest(projectPath) || IsTest(projectName);
    }

    public static bool HasSegment(string path, string segment)
    {
        foreach (var part in MapPaths.Normalize(path).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, segment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool Contains(string text, string fragment)
    {
        return text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Segments of a path without the empty ones, so a report never shows a double slash.</summary>
    public static string[] Segments(string path)
    {
        return MapPaths.Normalize(path).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
    }

    public static string[] Sorted(IEnumerable<string> values)
    {
        var list = new List<string>(values);
        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }
}
