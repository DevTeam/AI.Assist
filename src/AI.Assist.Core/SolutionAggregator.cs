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
        ordered.Sort((left, right) => string.CompareOrdinal(left.Project, right.Project));
        map.Projects.AddRange(ordered);

        var declarations = new Dictionary<string, List<SymbolEntry>>(StringComparer.Ordinal);
        var users = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var files = new Dictionary<string, FileCard>(StringComparer.Ordinal);

        foreach (var project in ordered)
        {
            foreach (var diagnostic in project.Diagnostics)
            {
                map.Diagnostics.Add(project.Project + ": " + diagnostic);
            }

            foreach (var symbol in project.Symbols)
            {
                map.SymbolRows++;
                if (symbol.Documentation.Length > 0)
                {
                    map.Documented++;
                }

                List<SymbolEntry> list;
                if (!declarations.TryGetValue(symbol.Id, out list))
                {
                    list = new List<SymbolEntry>();
                    declarations[symbol.Id] = list;
                }

                list.Add(symbol);

                foreach (var dependency in symbol.Dependencies)
                {
                    HashSet<string> set;
                    if (!users.TryGetValue(dependency, out set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        users[dependency] = set;
                    }

                    set.Add(symbol.Id);
                }
            }

            foreach (var card in project.Files)
            {
                // A file compiled into two projects keeps the card of the project that owns it; the
                // ordinal comparison makes the choice independent of build order.
                FileCard? existing;
                if (!files.TryGetValue(card.Path, out existing) || string.CompareOrdinal(card.Project, existing.Project) < 0)
                {
                    files[card.Path] = card;
                }
            }
        }

        var ids = new List<string>(declarations.Keys);
        ids.Sort(StringComparer.Ordinal);
        foreach (var id in ids)
        {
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
                id,
                first.Project,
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
            parts.Add(project.Project + ":" + project.Fingerprint);
        }

        map.Fingerprint = _hashing.OfSet(parts);
        return map;
    }
}
