using System;
using System.IO;
using AI.Assist.Abstractions;

namespace AI.Assist.Core;

/// <summary>
/// Finds the facts a container generator wrote about the compositions of a project and reads them.
/// The facts are not derived from the sources: they are the generator's own statement, so this class
/// never re-derives them from Roslyn and never checks a record against a declaration.
/// </summary>
public interface IDiFactsProvider
{
    /// <summary>
    /// Reads the facts of a project. A missing file is a normal state and yields
    /// <see cref="DiFactsAttachment.None"/>; a file of another schema, generator or assembly is
    /// refused and its reason is returned as a diagnostic of the map.
    /// </summary>
    DiFactsAttachment Read(IndexRequest request);

    /// <summary>
    /// Reads the facts of a project from the path the build published for them. A container generator
    /// outside this package writes there, so the path is authoritative when it is set: it comes from
    /// MSBuild and not from a guess about the intermediate directory of the project.
    /// </summary>
    DiFactsAttachment Read(IndexRequest request, string factsPath);
}

/// <summary>What the provider found: the facts, the text they were read from and how to report a refusal.</summary>
public sealed class DiFactsAttachment
{
    public static readonly DiFactsAttachment None = new DiFactsAttachment(new DiFacts(), string.Empty, string.Empty, string.Empty);

    public DiFactsAttachment(DiFacts facts, string fingerprint, string text, string diagnostic, string sourcePath = "")
    {
        Facts = facts;
        Fingerprint = fingerprint;
        Text = text;
        Diagnostic = diagnostic;
        SourcePath = sourcePath;
    }

    public DiFacts Facts { get; }

    /// <summary>
    /// The absolute path the facts were read from, accepted or refused; empty when no facts file was
    /// found. The map copies accepted facts into its work directory, and the source tells the copy
    /// apart from the file a container generator writes there itself: only a copy the map made is
    /// removed when the container refuses its file or reports none.
    /// </summary>
    public string SourcePath { get; }

    /// <summary>The fingerprint the generator wrote into the meta line; empty when there are no facts.</summary>
    public string Fingerprint { get; }

    /// <summary>The sidecar text exactly as the generator wrote it, or an empty string.</summary>
    public string Text { get; }

    /// <summary>Why a found file was refused; empty when the file was accepted or absent.</summary>
    public string Diagnostic { get; }

    public bool HasFacts => Text.Length > 0;

    /// <summary>The number of records, which the manifest reports next to the symbol count.</summary>
    public int Entries =>
        Facts.Setups.Count + Facts.Roots.Count + Facts.Bindings.Count + Facts.Edges.Count + Facts.Diagnostics.Count;
}

/// <summary>
/// The provider of the facts of one project. The generator writes them next to the project, because a
/// source generator knows the directory of a source file and not the work directory of the map; the
/// map therefore looks for the file next to the project and copies it into the work directory when it
/// writes a map.
/// </summary>
public sealed class DiFactsProvider : IDiFactsProvider
{
    private readonly INdJson _ndJson;
    private readonly IMapPaths _paths;
    private readonly IDiFactsWriter _writer;

    public DiFactsProvider(INdJson ndJson, IMapPaths paths, IDiFactsWriter writer)
    {
        _ndJson = ndJson;
        _paths = paths;
        _writer = writer;
    }

    public DiFactsAttachment Read(IndexRequest request) =>
        Read(request, request.FactsPath);

    public DiFactsAttachment Read(IndexRequest request, string factsPath)
    {
        foreach (var candidate in DiFactsPaths.Candidates(request, _paths, factsPath))
        {
            if (!File.Exists(candidate))
            {
                continue;
            }

            string text;
            try
            {
                text = _ndJson.ReadText(candidate);
            }
            catch (IOException)
            {
                // The file exists and belongs to the container: it is not read now, and the map must
                // not treat its own copy as the source and delete this file either.
                return new DiFactsAttachment(new DiFacts(), string.Empty, string.Empty, "DI facts: the file could not be read (" + _paths.FileName(candidate) + ")", candidate);
            }
            catch (UnauthorizedAccessException)
            {
                return new DiFactsAttachment(new DiFacts(), string.Empty, string.Empty, "DI facts: the file could not be read (" + _paths.FileName(candidate) + ")", candidate);
            }

            var result = _writer.Parse(text, AssemblyOf(request));
            if (!result.Accepted)
            {
                return new DiFactsAttachment(new DiFacts(), string.Empty, string.Empty, "DI facts: " + result.Reason + " (" + _paths.FileName(candidate) + ")", candidate);
            }

            return new DiFactsAttachment(result.Facts, result.Fingerprint, text, string.Empty, candidate);
        }

        return DiFactsAttachment.None;
    }

    /// <summary>
    /// The assembly the facts must describe. A generator writes the name of the compilation, which is
    /// <c>AssemblyName</c> and differs from the file name of the project whenever the project sets it;
    /// a request without an assembly - a hand-built one in a test - falls back to the project name,
    /// which is what a project without an <c>AssemblyName</c> produces anyway.
    /// </summary>
    private static string AssemblyOf(IndexRequest request) =>
        string.IsNullOrEmpty(request.AssemblyName) ? request.ProjectName : request.AssemblyName;
}
