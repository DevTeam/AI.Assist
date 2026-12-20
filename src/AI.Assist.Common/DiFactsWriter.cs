using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AI.Assist.Abstractions;

namespace AI.Assist.Common;

/// <summary>
/// Writes and reads the facts a compile-time container generator reports about the compositions of a
/// project. The format is one JSON object per line: the first line is always <see cref="DiMeta"/>, the
/// rest are records sorted by kind and composition with the ordinal comparer, so two runs of the same
/// generator produce the same bytes and a diff is readable.
/// </summary>
public sealed class DiFactsWriter : IDiFactsWriter
{
    private readonly INdJson _ndJson;
    private readonly IHashing _hashing;

    public DiFactsWriter(INdJson ndJson, IHashing hashing)
    {
        _ndJson = ndJson;
        _hashing = hashing;
    }

    /// <summary>
    /// The text of a facts file with its fingerprint already computed over the record lines. The meta
    /// line carries the fingerprint, so the fingerprint cannot cover it without becoming circular.
    /// </summary>
    public string Render(DiFacts facts)
    {
        var lines = RecordLines(facts);
        var meta = new DiMeta
        {
            Generator = IDiFactsSchema.Generator,
            GeneratorVersion = facts.GeneratorVersion,
            Assembly = facts.Assembly,
            Fingerprint = _hashing.Sha256(Join(lines)),
            Setups = facts.Setups.Count
        };

        var builder = new StringBuilder();
        builder.Append(_ndJson.Serialize(meta)).Append('\n');
        foreach (var line in lines)
        {
            builder.Append(line).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Writes the facts of a project, replacing the previous file whole. The write goes through
    /// <see cref="INdJson.WriteText"/>, which writes a temporary file and replaces the target, so a
    /// reader never sees half a file. Returns the meta line that was written.
    /// </summary>
    public DiMeta Write(string path, DiFacts facts)
    {
        var text = Render(facts);
        _ndJson.WriteText(path, text);
        return MetaOf(text);
    }

    /// <summary>
    /// Reads a facts file and decides whether it describes this project. A missing file is a normal
    /// state and not a problem, so it yields <see cref="DiFactsReadResult.Missing"/>. A file of another
    /// schema, of another generator or of another assembly is refused with a reason a caller can log.
    /// </summary>
    public DiFactsReadResult Read(string path, string assemblyName)
    {
        if (!File.Exists(path))
        {
            return DiFactsReadResult.Missing();
        }

        string text;
        try
        {
            text = _ndJson.ReadText(path);
        }
        catch (IOException)
        {
            return DiFactsReadResult.Missing();
        }
        catch (UnauthorizedAccessException)
        {
            return DiFactsReadResult.Missing();
        }

        return Parse(text, assemblyName);
    }

    /// <summary>Reads a facts file that is already in memory; the same rules apply as in <see cref="Read"/>.</summary>
    public DiFactsReadResult Parse(string text, string assemblyName)
    {
        var lines = Split(text);
        if (lines.Count == 0)
        {
            return DiFactsReadResult.Refused("the facts file is empty");
        }

        var meta = _ndJson.Deserialize<DiMeta>(lines[0]);
        if (meta == null || !string.Equals(meta.Kind, IDiFactsSchema.MetaKind, StringComparison.Ordinal))
        {
            return DiFactsReadResult.Refused("the facts file has no meta line");
        }

        if (meta.Schema != IDiFactsSchema.SchemaVersion)
        {
            return DiFactsReadResult.Refused(
                "the facts file has schema " + _ndJson.ToInvariant(meta.Schema)
                + ", this reader reads " + _ndJson.ToInvariant(IDiFactsSchema.SchemaVersion));
        }

        if (!string.Equals(meta.Generator, IDiFactsSchema.Generator, StringComparison.Ordinal))
        {
            return DiFactsReadResult.Refused(
                "the facts file was written by generator \"" + meta.Generator + "\", this reader reads \"" + IDiFactsSchema.Generator + "\"");
        }

        if (!string.IsNullOrEmpty(assemblyName)
            && !string.Equals(meta.Assembly, assemblyName, StringComparison.Ordinal))
        {
            return DiFactsReadResult.Refused(
                "the facts file describes the assembly \"" + meta.Assembly + "\", not \"" + assemblyName + "\"");
        }

        var facts = new DiFacts
        {
            GeneratorVersion = meta.GeneratorVersion,
            Assembly = meta.Assembly
        };

        for (var index = 1; index < lines.Count; index++)
        {
            var kind = KindOf(lines[index]);
            switch (kind)
            {
                case IDiFactsSchema.SetupKind:
                    Add(facts.Setups, _ndJson.Deserialize<DiSetup>(lines[index]));
                    break;
                case IDiFactsSchema.RootKind:
                    Add(facts.Roots, _ndJson.Deserialize<DiRoot>(lines[index]));
                    break;
                case IDiFactsSchema.BindingKind:
                    Add(facts.Bindings, _ndJson.Deserialize<DiBinding>(lines[index]));
                    break;
                case IDiFactsSchema.EdgeKind:
                    Add(facts.Edges, _ndJson.Deserialize<DiEdge>(lines[index]));
                    break;
                case IDiFactsSchema.DiagnosticKind:
                    Add(facts.Diagnostics, _ndJson.Deserialize<DiDiagnostic>(lines[index]));
                    break;
            }
        }

        return DiFactsReadResult.Of(facts, meta);
    }

    /// <summary>The meta line of the text <see cref="Render"/> produced, without touching the disk.</summary>
    public DiMeta MetaOf(string text)
    {
        var lines = Split(text);
        var meta = lines.Count > 0 ? _ndJson.Deserialize<DiMeta>(lines[0]) : null;
        return meta ?? new DiMeta();
    }

    /// <summary>
    /// The record lines of the facts, sorted by kind and then by composition with the ordinal
    /// comparer. A record of the same kind and composition keeps the order of the serialized line, so
    /// two runs of one generator over the same graph produce the same bytes.
    /// </summary>
    private List<string> RecordLines(DiFacts facts)
    {
        var records = new List<string>();
        foreach (var setup in facts.Setups)
        {
            records.Add(_ndJson.Serialize(setup));
        }

        foreach (var root in facts.Roots)
        {
            records.Add(_ndJson.Serialize(root));
        }

        foreach (var binding in facts.Bindings)
        {
            records.Add(_ndJson.Serialize(binding));
        }

        foreach (var edge in facts.Edges)
        {
            records.Add(_ndJson.Serialize(edge));
        }

        foreach (var diagnostic in facts.Diagnostics)
        {
            records.Add(_ndJson.Serialize(diagnostic));
        }

        records.Sort(CompareRecords);
        return records;
    }

    /// <summary>
    /// Orders records by kind and then by the whole line. The kind is the first member of every
    /// record, so comparing the lines in ordinal order is the sorter the format documents and it
    /// needs no second field of a record to be interpreted.
    /// </summary>
    private static int CompareRecords(string left, string right) =>
        string.CompareOrdinal(left, right);

    private static string KindOf(string line)
    {
        // The kind is written first by every record type, so a plain scan avoids a second parse of a
        // line the reader will parse anyway.
        const string marker = "\"kind\":\"";
        var start = line.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        start += marker.Length;
        var end = line.IndexOf('"', start);
        return end > start ? line.Substring(start, end - start) : string.Empty;
    }

    private static void Add<T>(List<T> target, T? item)
        where T : class
    {
        if (item != null)
        {
            target.Add(item);
        }
    }

    private static string Join(List<string> lines)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < lines.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('\n');
            }

            builder.Append(lines[index]);
        }

        return builder.ToString();
    }

    private static List<string> Split(string text)
    {
        var result = new List<string>();
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var line in normalized.Split('\n'))
        {
            if (line.Trim().Length > 0)
            {
                result.Add(line);
            }
        }

        return result;
    }
}
