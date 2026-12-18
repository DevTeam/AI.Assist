using System;
using System.Collections.Generic;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Merges the work directories of every project into one view of the solution: one declaration per
/// documentation id, one card per file and the reverse edges across project boundaries.
/// </summary>
public interface ISolutionAggregator
{
    SolutionMap Aggregate(IEnumerable<IndexResult> projects, string revision);
}

/// <summary>The merge of the maps of a solution into one view.</summary>
public sealed class SolutionAggregator : ISolutionAggregator
{
    private readonly IHashing _hashing;

    public SolutionAggregator(IHashing hashing)
    {
        _hashing = hashing;
    }

    public SolutionMap Aggregate(IEnumerable<IndexResult> projects, string revision)
    {
        var map = new SolutionMap { Revision = revision };
        var ordered = new List<IndexResult>(projects);

        // A project built for several frameworks is several maps of one project. They are ordered by
        // the framework inside the project, so a reader of the map sees the frameworks of one project
        // together and the order never depends on the order a build finished in.
        ordered.Sort(CompareProjects);
        map.Projects.AddRange(ordered);

        var declarations = new Dictionary<string, List<SymbolEntry>>(StringComparer.Ordinal);
        var users = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var files = new Dictionary<string, FileCard>(StringComparer.Ordinal);

        foreach (var project in ordered)
        {
            foreach (var diagnostic in project.Diagnostics)
            {
                map.Diagnostics.Add(Target(project) + ": " + diagnostic);
            }

            foreach (var symbol in project.Symbols)
            {
                map.SymbolRows++;
                if (symbol.Documentation.Length > 0)
                {
                    map.Documented++;
                }

                // A declaration is identified by its framework and its id: the same type compiled for
                // net8.0 and for netstandard2.0 is two declarations of two maps, and merging them would
                // make one of the frameworks disappear from the reverse edges of the other.
                var key = Key(project.Framework, symbol.Id);
                List<SymbolEntry> list;
                if (!declarations.TryGetValue(key, out list))
                {
                    list = new List<SymbolEntry>();
                    declarations[key] = list;
                }

                list.Add(symbol);

                foreach (var dependency in symbol.Dependencies)
                {
                    var dependencyKey = Key(project.Framework, dependency);
                    HashSet<string> set;
                    if (!users.TryGetValue(dependencyKey, out set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        users[dependencyKey] = set;
                    }

                    set.Add(symbol.Id);
                }
            }

            foreach (var card in project.Files)
            {
                // A file compiled into two projects — or into two frameworks of one project — keeps one
                // card; the ordinal comparison makes the choice independent of build order.
                FileCard? existing;
                if (!files.TryGetValue(card.Path, out existing) || CompareOwners(project, existing) < 0)
                {
                    files[card.Path] = card;
                }
            }
        }

        var ids = new List<string>(declarations.Keys);
        ids.Sort(CompareKeys);
        foreach (var id in ids)
        {
            var framework = FrameworkOf(id);
            var list = declarations[id];
            list.Sort((left, right) => string.CompareOrdinal(left.Project, right.Project));
            var first = list[0];

            var declaring = new List<string>();
            foreach (var entry in list)
            {
                if (!declaring.Contains(entry.Project))
                {
                    declaring.Add(entry.Project);
                }
            }

            HashSet<string> set;
            if (!users.TryGetValue(id, out set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
            }

            // The project's own reverse edges plus the cross-project ones, as one sorted array.
            var union = new HashSet<string>(set, StringComparer.Ordinal);
            foreach (var entry in list)
            {
                foreach (var user in entry.UsedBy)
                {
                    union.Add(user);
                }
            }

            var usedBy = new List<string>(union);
            usedBy.Sort(StringComparer.Ordinal);

            map.Symbols.Add(new SolutionSymbol(
                IdOf(id),
                first.Project,
                framework,
                first.File,
                first.Signature,
                first.Kind,
                first.Span,
                first.Documentation,
                declaring.ToArray(),
                usedBy.ToArray()));
        }

        var paths = new List<string>(files.Keys);
        paths.Sort(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            map.Files.Add(files[path]);
        }

        var parts = new List<string>();
        foreach (var project in ordered)
        {
            parts.Add(Target(project) + ":" + project.Fingerprint);
        }

        map.Fingerprint = _hashing.OfSet(parts);
        return map;
    }

    /// <summary>
    /// Orders the maps of a solution: by the name of the project and then by the framework, so the
    /// frameworks of one project stand together and the order never depends on which build finished
    /// first.
    /// </summary>
    private static int CompareProjects(IndexResult left, IndexResult right)
    {
        var byProject = string.CompareOrdinal(left.Project, right.Project);
        return byProject != 0 ? byProject : string.CompareOrdinal(left.Framework, right.Framework);
    }

    private static int CompareOwners(IndexResult project, FileCard existing)
    {
        var byProject = string.CompareOrdinal(project.Project, existing.Project);
        return byProject != 0 ? byProject : string.CompareOrdinal(project.Framework, existing.Framework);
    }

    /// <summary>A project and the framework it was built for, as a reader of the map names them.</summary>
    private static string Target(IndexResult project) =>
        project.Framework.Length == 0 ? project.Project : project.Project + " (" + project.Framework + ")";

    private const char Separator = '\u0000';

    private static string Key(string framework, string id) => framework + Separator + id;

    private static string IdOf(string key)
    {
        var separator = key.IndexOf(Separator);
        return separator < 0 ? key : key.Substring(separator + 1);
    }

    private static string FrameworkOf(string key)
    {
        var separator = key.IndexOf(Separator);
        return separator < 0 ? string.Empty : key.Substring(0, separator);
    }

    /// <summary>The declarations are named by id first and by framework second, as a reader looks them up.</summary>
    private static int CompareKeys(string left, string right)
    {
        var byId = string.CompareOrdinal(IdOf(left), IdOf(right));
        return byId != 0 ? byId : string.CompareOrdinal(FrameworkOf(left), FrameworkOf(right));
    }
}
