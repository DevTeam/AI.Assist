namespace AI.Assist.Abstractions;

/// <summary>
/// Reads and writes the facts a compile-time container generator reports about the compositions of a
/// project. The format is a contract of its own: a writer in another repository produces the bytes a
/// reader here accepts, so both sides refer to this interface and the DTOs of the facts.
/// </summary>
public interface IDiFactsWriter
{
    /// <summary>
    /// The text of a facts file with its fingerprint already computed over the record lines.
    /// </summary>
    string Render(DiFacts facts);

    /// <summary>Writes the facts of a project whole and returns the meta line that was written.</summary>
    DiMeta Write(string path, DiFacts facts);

    /// <summary>Reads a facts file and refuses one that describes another schema, generator or assembly.</summary>
    DiFactsReadResult Read(string path, string assemblyName);

    /// <summary>Reads a facts file that is already in memory; the same rules apply as in <see cref="Read"/>.</summary>
    DiFactsReadResult Parse(string text, string assemblyName);

    /// <summary>The meta line of the text <see cref="Render"/> produced, without touching the disk.</summary>
    DiMeta MetaOf(string text);
}
