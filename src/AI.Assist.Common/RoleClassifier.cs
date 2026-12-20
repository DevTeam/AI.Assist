using System;
using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Common;

/// <summary>
/// Assigns a file or a project to src, test, docs or other. The rules are the same for every consumer,
/// so the task, the generator and the CLI share one implementation of them.
/// </summary>
public sealed class RoleClassifier : IRoleClassifier
{
    private readonly IMapPaths _paths;

    public RoleClassifier(IMapPaths paths)
    {
        _paths = paths;
    }

    public string Classify(string projectPath, string filePath)
    {
        var path = "/" + _paths.Normalize(filePath).TrimStart('/');
        var project = "/" + _paths.Normalize(projectPath).TrimStart('/');

        if (IsTest(project) || IsTest(path))
        {
            return IMapRoles.Test;
        }

        if (HasSegment(path, "docs") || HasSegment(path, "readme"))
        {
            return IMapRoles.Document;
        }

        return IMapRoles.Source;
    }

    public bool IsTest(string path)
    {
        var normalized = "/" + _paths.Normalize(path).TrimStart('/');
        return HasSegment(normalized, "tests")
               || HasSegment(normalized, "test")
               || Contains(normalized, ".tests.")
               || Contains(normalized, ".test.")
               || Contains(normalized, ".integrationtests.")
               || Contains(normalized, ".usagetests.");
    }

    public bool IsTestProject(string projectPath, string projectName)
    {
        return IsTest(projectPath) || IsTest(projectName);
    }

    public bool HasSegment(string path, string segment)
    {
        foreach (var part in _paths.Normalize(path).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, segment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public bool Contains(string text, string fragment)
    {
        return text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public string[] Segments(string path)
    {
        return _paths.Normalize(path).Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
    }

    public string[] Sorted(IEnumerable<string> values)
    {
        var list = new List<string>(values);
        list.Sort(StringComparer.Ordinal);
        return list.ToArray();
    }
}
